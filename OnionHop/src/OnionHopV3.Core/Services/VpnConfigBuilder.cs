using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OnionHopV3.Core.Services;

/// <summary>
/// Builds sing-box JSON config for VPN routing. Internal for testability.
/// </summary>
internal static class VpnConfigBuilder
{
    public static string BuildJson(
        bool hybridRouting,
        bool secureDns,
        int socksPort,
        IReadOnlyList<string> torAppProcessNames,
        IReadOnlyList<string> bypassAppProcessNames,
        bool routeAllWebTrafficThroughTor,
        bool blockQuicForTorApps,
        bool blockUdpTraffic,
        string? dohServer,
        int dohServerPort,
        string? dohPath,
        string? tunStack,
        int? tunMtu,
        bool tunStrictRoute,
        bool tunIncludeIpv6 = true,
        string? interfaceName = null,
        IReadOnlyList<string>? bypassRoutingEntries = null,
        IReadOnlyList<string>? blockRoutingEntries = null,
        IReadOnlyList<string>? bypassCountries = null,
        IReadOnlyList<string>? blockCountries = null,
        IReadOnlyList<string>? bypassSiteCategories = null,
        IReadOnlyList<string>? blockSiteCategories = null,
        Func<string, string?>? localRuleSetPath = null,
        string? networkDnsServer = null)
    {
        // Important: Tor's pluggable transports must bypass the tunnel ("tor" outbound),
        // otherwise they can end up routed back into Tor, causing a bootstrap loop and bridge failures.
        var torRelatedProcessNames = BuildTorRelatedProcessNames();
        var torApps = BuildAppPathPatterns(torAppProcessNames);
        var bypassApps = BuildAppPathPatterns(bypassAppProcessNames);

        var rules = new List<object>
        {
            new { action = "sniff" },
            new { process_name = torRelatedProcessNames, outbound = "direct" },
            new { ip_is_private = true, outbound = "direct" }
        };

        // User routing rules (issue #55): send chosen domains / IP ranges direct (bypass Tor) or block
        // them outright. Added before the hybrid / full-tunnel catch-alls so they take precedence in
        // both modes. Block is listed before bypass so a domain in both is blocked. NOTE: anything set
        // to "direct" leaves Tor with the real IP - the UI makes that explicit.
        var (blockDomains, blockIps) = ClassifyRoutingEntries(blockRoutingEntries);
        var (bypassDomains, bypassIps) = ClassifyRoutingEntries(bypassRoutingEntries);
        if (blockDomains.Count > 0) { rules.Add(new { domain_suffix = blockDomains, outbound = "block" }); }
        if (blockIps.Count > 0) { rules.Add(new { ip_cidr = blockIps, outbound = "block" }); }
        if (bypassDomains.Count > 0) { rules.Add(new { domain_suffix = bypassDomains, outbound = "direct" }); }
        if (bypassIps.Count > 0) { rules.Add(new { ip_cidr = bypassIps, outbound = "direct" }); }

        // Country routing (issue #55): keep whole countries direct (bypass Tor) or block them, matched
        // by destination IP via sing-box geoip rule-sets. The rule-sets are remote and carry an
        // update_interval, so sing-box fetches and auto-refreshes them itself - no static GeoIP DB to
        // ship or hand-update. Block wins over bypass for a country listed in both. As with the manual
        // rules above, a bypassed country leaves Tor with the real IP (the UI says so).
        var (geoIpRuleSets, geoIpRules) = BuildCountryGeoRules(bypassCountries, blockCountries, localRuleSetPath);
        rules.AddRange(geoIpRules);

        // Domain-category routing (issue #55): keep or block whole categories of domains (ads, a
        // country's sites, etc.) using sing-box geosite rule-sets, also remote + auto-updating.
        var (geoSiteRuleSets, geoSiteRules) = BuildGeositeRules(bypassSiteCategories, blockSiteCategories, localRuleSetPath);
        rules.AddRange(geoSiteRules);

        var geoRuleSets = new List<object>();
        geoRuleSets.AddRange(geoIpRuleSets);
        geoRuleSets.AddRange(geoSiteRuleSets);

        if (!hybridRouting)
        {
            // Insert at index 2 (after sniff + the pluggable-transport direct rule), NOT index 1.
            // hijack-dns must come AFTER the PT-direct rule so a transport's own DNS lookups (e.g.
            // snowflake resolving its broker/front domain, webtunnel resolving its url host) go out
            // directly instead of being captured and sent to the Tor-detoured resolver - which can't
            // answer until Tor is bootstrapped, the very thing the transport is trying to do. Putting
            // it before PT-direct deadlocks snowflake with "broker failure: no answer".
            rules.Insert(2, new { protocol = "dns", action = "hijack-dns" });
            rules.Add(new { network = "udp", outbound = "block" });
        }
        else
        {
            // Same ordering rule as above: PT DNS must bypass the hijack so transports can bootstrap.
            rules.Insert(2, new { protocol = "dns", action = "hijack-dns" });

            if (bypassAppProcessNames.Count > 0)
            {
                // Allow bypassing Tor even if "route all web traffic" is enabled.
                rules.Add(new { process_path_regex = bypassApps, outbound = "direct" });
            }

            // Tor cannot carry UDP, so UDP from an app that is meant to go through Tor has to be
            // blocked or it silently escapes the tunnel. In hybrid mode that is the only traffic worth
            // blocking: an app the user left direct never touches Tor, so killing its UDP protects
            // nothing and breaks QUIC, which is what YouTube and other HTTP/3 sites rely on. This used
            // to be a blanket block that also hit those direct apps, so "route my torrent client
            // through Tor, keep my browser direct" left the browser unable to load YouTube.
            if ((blockUdpTraffic || blockQuicForTorApps) && torAppProcessNames.Count > 0)
            {
                rules.Add(new { process_path_regex = torApps, network = "udp", outbound = "block" });
            }

            if (blockUdpTraffic && routeAllWebTrafficThroughTor)
            {
                // Web traffic is being forced through Tor below, so QUIC has to go too: otherwise a
                // browser simply uses HTTP/3 over UDP 443 and routes around it. Apps in the bypass
                // list matched further up and keep their UDP.
                rules.Add(new { network = "udp", port = 443, outbound = "block" });
            }

            if (torAppProcessNames.Count > 0)
            {
                rules.Add(new { process_path_regex = torApps, outbound = "tor" });
            }

            if (routeAllWebTrafficThroughTor)
            {
                rules.Add(new { network = "tcp", port = new[] { 80, 443 }, outbound = "tor" });
            }
        }

        var resolvedDohServer = string.IsNullOrWhiteSpace(dohServer) ? "cloudflare-dns.com" : dohServer.Trim();
        var resolvedDohPath = string.IsNullOrWhiteSpace(dohPath) ? "/dns-query" : dohPath.Trim();
        if (!resolvedDohPath.StartsWith("/", StringComparison.Ordinal))
        {
            resolvedDohPath = "/" + resolvedDohPath;
        }
        var resolvedDohPort = dohServerPort is > 0 and <= 65535 ? dohServerPort : 443;
        var resolvedTunStack = NormalizeTunStack(tunStack);
        var resolvedTunMtu = tunMtu is >= 576 and <= 9000 ? tunMtu : null;

        var tunInbound = new Dictionary<string, object?>
        {
            ["type"] = "tun",
            ["tag"] = "tun-in",
            ["interface_name"] = string.IsNullOrWhiteSpace(interfaceName)
                ? (OperatingSystem.IsMacOS() ? "utun99" : "OnionHop")
                : interfaceName,
            // Only claim an IPv6 address when the machine actually has IPv6. Assigning one on a system
            // where IPv6 is turned off makes sing-box abort the whole tunnel with
            // "configure tun interface: set ipv6 address: Element not found", so the connection died
            // right after Tor came up (#81). With IPv6 off there is no IPv6 traffic to carry anyway.
            ["address"] = tunIncludeIpv6
                ? new[] { "172.19.0.1/30", "fdfe:dcba:9876::1/126" }
                : new[] { "172.19.0.1/30" },
            ["auto_route"] = true,
            ["strict_route"] = tunStrictRoute,
            ["stack"] = resolvedTunStack
        };
        if (resolvedTunMtu.HasValue)
        {
            tunInbound["mtu"] = resolvedTunMtu.Value;
        }

        // sing-box requires a domain resolver when a server is specified by hostname (e.g. cloudflare-dns.com).
        // Provide a bootstrap resolver and set route.default_domain_resolver to avoid startup failures.
        var dnsServers = new List<object>();

        var dohIsIp = IPAddress.TryParse(resolvedDohServer, out _);
        if (secureDns && !dohIsIp)
        {
            dnsServers.Add(hybridRouting
                ? new Dictionary<string, object?>
                {
                    ["tag"] = "bootstrap",
                    ["type"] = "udp",
                    ["server"] = "1.1.1.1",
                    ["server_port"] = 53
                }
                : new Dictionary<string, object?>
                {
                    ["tag"] = "bootstrap",
                    ["type"] = "tcp",
                    ["server"] = "1.1.1.1",
                    ["server_port"] = 53,
                    ["detour"] = "tor"
                });
        }

        var remoteDnsServer = new Dictionary<string, object?>
        {
            ["tag"] = "remote"
        };

        if (secureDns)
        {
            remoteDnsServer["type"] = "https";
            remoteDnsServer["server"] = resolvedDohServer;
            remoteDnsServer["server_port"] = resolvedDohPort;
            remoteDnsServer["path"] = resolvedDohPath;

            if (!hybridRouting)
            {
                remoteDnsServer["detour"] = "tor";
            }

            if (!dohIsIp)
            {
                remoteDnsServer["domain_resolver"] = "bootstrap";
            }
        }
        else
        {
            if (hybridRouting)
            {
                remoteDnsServer["type"] = "udp";
                remoteDnsServer["server"] = "1.1.1.1";
                remoteDnsServer["server_port"] = 53;
            }
            else
            {
                remoteDnsServer["type"] = "tcp";
                remoteDnsServer["server"] = "1.1.1.1";
                remoteDnsServer["server_port"] = 53;
                remoteDnsServer["detour"] = "tor";
            }
        }

        dnsServers.Add(remoteDnsServer);

        // Hybrid mode used to resolve EVERY process through the direct resolver above, because the
        // dns block had no rules at all. That leaked the browsing domains of the very apps the user
        // had chosen to route through Tor: the connection took Tor, but the lookup that preceded it
        // went straight to the direct resolver, so the ISP and that resolver saw every domain. DNS
        // now follows the traffic instead (reported after 3.7.12).
        var dnsRules = new List<object>();
        if (hybridRouting && (torAppProcessNames.Count > 0 || routeAllWebTrafficThroughTor))
        {
            // Resolving the DoH hostname must itself go through Tor, otherwise the lookup for
            // cloudflare-dns.com is the thing that leaks.
            var needsTorBootstrap = secureDns && !dohIsIp;
            if (needsTorBootstrap)
            {
                dnsServers.Add(new Dictionary<string, object?>
                {
                    ["tag"] = "bootstrap-tor",
                    ["type"] = "tcp",
                    ["server"] = "1.1.1.1",
                    ["server_port"] = 53,
                    ["detour"] = "tor"
                });
            }

            var torDnsServer = new Dictionary<string, object?>
            {
                ["tag"] = "remote-tor"
            };
            if (secureDns)
            {
                torDnsServer["type"] = "https";
                torDnsServer["server"] = resolvedDohServer;
                torDnsServer["server_port"] = resolvedDohPort;
                torDnsServer["path"] = resolvedDohPath;
                torDnsServer["detour"] = "tor";
                if (needsTorBootstrap)
                {
                    torDnsServer["domain_resolver"] = "bootstrap-tor";
                }
            }
            else
            {
                // Tor carries TCP, not UDP, so plain DNS over Tor has to be TCP. An IP literal needs
                // no domain resolver, which keeps this path free of a bootstrap lookup entirely.
                torDnsServer["type"] = "tcp";
                torDnsServer["server"] = "1.1.1.1";
                torDnsServer["server_port"] = 53;
                torDnsServer["detour"] = "tor";
            }

            dnsServers.Add(torDnsServer);

            // Apps the user explicitly bypassed are matched first: they never touch Tor, so sending
            // their lookups through it would only make them slow, and it would contradict the choice
            // the user made in the bypass list.
            if (bypassAppProcessNames.Count > 0)
            {
                dnsRules.Add(new { process_path_regex = bypassApps, server = "remote" });
            }

            if (torAppProcessNames.Count > 0)
            {
                dnsRules.Add(new { process_path_regex = torApps, server = "remote-tor" });
            }
        }

        // Lookups for the domains routed around Tor follow their traffic too (#92). They went through
        // Tor like every other lookup, so whenever Tor stalled on a censored network, the sites set to
        // go direct stopped loading as well, although their connections never touch Tor. Full-tunnel
        // mode has no direct resolver, so they use the network's own, read before the tunnel starts;
        // hybrid mode already sends direct traffic to "remote". Countries are matched by IP address,
        // which is only known after the lookup, so they keep resolving through Tor.
        var bypassGeositeTags = GetBypassGeositeTags(bypassSiteCategories, blockSiteCategories);
        if (bypassDomains.Count > 0 || bypassGeositeTags.Count > 0)
        {
            var directDnsTag = "remote";
            if (!hybridRouting)
            {
                directDnsTag = "network";
                dnsServers.Add(new Dictionary<string, object?>
                {
                    ["tag"] = directDnsTag,
                    ["type"] = "udp",
                    ["server"] = string.IsNullOrWhiteSpace(networkDnsServer) ? "1.1.1.1" : networkDnsServer.Trim(),
                    ["server_port"] = 53
                });
            }

            var bypassDnsRules = new List<object>();
            if (bypassDomains.Count > 0)
            {
                bypassDnsRules.Add(new { domain_suffix = bypassDomains, server = directDnsTag });
            }

            if (bypassGeositeTags.Count > 0)
            {
                bypassDnsRules.Add(new { rule_set = bypassGeositeTags, server = directDnsTag });
            }

            // Ahead of the per-app rules, the same way the route rules send these domains direct first.
            dnsRules.InsertRange(0, bypassDnsRules);
        }

        // With "route all web traffic through Tor" on, everything not explicitly bypassed leaves via
        // Tor, so its DNS has to as well or the domains leak ahead of the connections.
        var dnsFinal = hybridRouting && routeAllWebTrafficThroughTor ? "remote-tor" : "remote";

        var route = new Dictionary<string, object?>
        {
            ["auto_detect_interface"] = true,
            ["default_domain_resolver"] = "remote",
            ["rules"] = rules,
            ["final"] = hybridRouting ? "direct" : "tor"
        };
        if (geoRuleSets.Count > 0)
        {
            route["rule_set"] = geoRuleSets;
        }

        var config = new
        {
            log = new
            {
                level = secureDns ? "debug" : "info",
                timestamp = true
            },
            dns = new
            {
                servers = dnsServers,
                rules = dnsRules,
                final = dnsFinal
            },
            inbounds = new object[]
            {
                tunInbound
            },
            outbounds = new object[]
            {
                new
                {
                    type = "socks",
                    tag = "tor",
                    server = "127.0.0.1",
                    server_port = socksPort,
                    version = "5"
                },
                new
                {
                    type = "direct",
                    tag = "direct"
                },
                new
                {
                    type = "block",
                    tag = "block"
                }
            },
            route
        };

        return JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
    }

    // Splits raw user routing entries (one per line/comma) into domain suffixes vs IP/CIDR ranges so
    // each can become the right kind of sing-box rule. Blank lines and '#' comments are ignored.
    internal static (List<string> Domains, List<string> IpCidrs) ClassifyRoutingEntries(IReadOnlyList<string>? entries)
    {
        var domains = new List<string>();
        var ipCidrs = new List<string>();
        if (entries == null)
        {
            return (domains, ipCidrs);
        }

        foreach (var raw in entries)
        {
            var e = raw?.Trim();
            if (string.IsNullOrEmpty(e) || e.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            if (LooksLikeIpOrCidr(e))
            {
                ipCidrs.Add(e);
            }
            else
            {
                var domain = NormalizeRoutingDomain(e);
                if (!string.IsNullOrEmpty(domain))
                {
                    domains.Add(domain);
                }
            }
        }

        return (domains, ipCidrs);
    }

    // Country routing helpers (issue #55). Builds the sing-box geoip rule-sets plus the route rules
    // that send chosen countries direct (bypass) or block them. Block wins when a country appears in
    // both lists, and each geoip rule-set is defined only once. A rule-set with a cached local copy
    // (issue #68: fetched through Tor in the background) is referenced as a local file, so the start
    // does not depend on raw.githubusercontent.com being reachable; otherwise it stays remote and
    // sing-box fetches/refreshes it itself.
    internal static (List<object> RuleSets, List<object> Rules) BuildCountryGeoRules(
        IReadOnlyList<string>? bypassCountries,
        IReadOnlyList<string>? blockCountries,
        Func<string, string?>? localRuleSetPath = null)
    {
        var ruleSets = new List<object>();
        var rules = new List<object>();

        var block = NormalizeCountryCodes(blockCountries);
        var bypass = new List<string>();
        foreach (var cc in NormalizeCountryCodes(bypassCountries))
        {
            if (!block.Contains(cc))
            {
                bypass.Add(cc);
            }
        }

        var defined = new HashSet<string>(StringComparer.Ordinal);
        void AddRuleSet(string cc)
        {
            var tag = "geoip-" + cc;
            if (!defined.Add(tag))
            {
                return;
            }

            var localPath = localRuleSetPath?.Invoke(tag);
            ruleSets.Add(localPath != null
                ? new Dictionary<string, object?>
                {
                    ["type"] = "local",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["path"] = localPath
                }
                : new Dictionary<string, object?>
                {
                    ["type"] = "remote",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["url"] = "https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set/geoip-" + cc + ".srs",
                    ["http_client"] = RuleSetHttpClient(),
                    ["update_interval"] = "7d"
                });
        }

        var blockTags = new List<string>();
        foreach (var cc in block) { AddRuleSet(cc); blockTags.Add("geoip-" + cc); }
        var bypassTags = new List<string>();
        foreach (var cc in bypass) { AddRuleSet(cc); bypassTags.Add("geoip-" + cc); }

        if (blockTags.Count > 0)
        {
            rules.Add(new { rule_set = blockTags, outbound = "block" });
        }
        if (bypassTags.Count > 0)
        {
            rules.Add(new { rule_set = bypassTags, outbound = "direct" });
        }

        return (ruleSets, rules);
    }

    // Accepts ISO 3166-1 alpha-2 country codes (case-insensitive), one per token. Invalid tokens are
    // dropped and duplicates collapsed. Lowercased to match the sing-geoip file names (geoip-ir.srs).
    /// <summary>
    /// How a remote rule-set is downloaded: straight out, not through Tor, since the files are public
    /// lists on GitHub and the tunnel is not up yet when the core first needs them. sing-box 1.14
    /// replaced the rule-set's "download_detour" with this "http_client" (the old option goes away in
    /// 1.16), and older cores reject it, so this goes with DependencyManager.SingBoxVersion.
    /// </summary>
    private static Dictionary<string, object?> RuleSetHttpClient() => new()
    {
        ["detour"] = "direct"
    };

    internal static List<string> NormalizeCountryCodes(IReadOnlyList<string>? entries)
    {
        var result = new List<string>();
        if (entries == null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var cc = raw.Trim().ToLowerInvariant();
            if (cc.Length == 2 &&
                cc[0] is >= 'a' and <= 'z' &&
                cc[1] is >= 'a' and <= 'z' &&
                seen.Add(cc))
            {
                result.Add(cc);
            }
        }

        return result;
    }

    // Builds the sing-box geosite rule-sets and route rules that send chosen domain categories direct
    // (bypass) or block them (e.g. category-ads-all). Block wins on conflict, and each geosite
    // rule-set is defined only once. Same local-vs-remote logic as BuildCountryGeoRules (issue #68).
    internal static (List<object> RuleSets, List<object> Rules) BuildGeositeRules(
        IReadOnlyList<string>? bypassCategories,
        IReadOnlyList<string>? blockCategories,
        Func<string, string?>? localRuleSetPath = null)
    {
        var ruleSets = new List<object>();
        var rules = new List<object>();

        var block = NormalizeGeositeCategories(blockCategories);
        var bypass = GetBypassGeositeCategories(bypassCategories, block);

        var defined = new HashSet<string>(StringComparer.Ordinal);
        void AddRuleSet(string cat)
        {
            var tag = "geosite-" + cat;
            if (!defined.Add(tag))
            {
                return;
            }

            var localPath = localRuleSetPath?.Invoke(tag);
            ruleSets.Add(localPath != null
                ? new Dictionary<string, object?>
                {
                    ["type"] = "local",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["path"] = localPath
                }
                : new Dictionary<string, object?>
                {
                    ["type"] = "remote",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["url"] = "https://raw.githubusercontent.com/SagerNet/sing-geosite/rule-set/geosite-" + cat + ".srs",
                    ["http_client"] = RuleSetHttpClient(),
                    ["update_interval"] = "7d"
                });
        }

        var blockTags = new List<string>();
        foreach (var cat in block) { AddRuleSet(cat); blockTags.Add("geosite-" + cat); }
        var bypassTags = new List<string>();
        foreach (var cat in bypass) { AddRuleSet(cat); bypassTags.Add("geosite-" + cat); }

        if (blockTags.Count > 0)
        {
            rules.Add(new { rule_set = blockTags, outbound = "block" });
        }
        if (bypassTags.Count > 0)
        {
            rules.Add(new { rule_set = bypassTags, outbound = "direct" });
        }

        return (ruleSets, rules);
    }

    // The rule-set tags of the categories that end up direct. A category in both lists is blocked.
    internal static List<string> GetBypassGeositeTags(IReadOnlyList<string>? bypassCategories, IReadOnlyList<string>? blockCategories) =>
        GetBypassGeositeCategories(bypassCategories, NormalizeGeositeCategories(blockCategories))
            .Select(cat => "geosite-" + cat)
            .ToList();

    private static List<string> GetBypassGeositeCategories(IReadOnlyList<string>? bypassCategories, List<string> block) =>
        NormalizeGeositeCategories(bypassCategories)
            .Where(cat => !block.Contains(cat))
            .ToList();

    // Accepts sing-geosite category names (case-insensitive), e.g. "category-ads-all", "google", "cn".
    // Keeps only [a-z0-9-] tokens, lowercased and deduped, to match the rule-set file names.
    internal static List<string> NormalizeGeositeCategories(IReadOnlyList<string>? entries)
    {
        var result = new List<string>();
        if (entries == null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var cat = raw.Trim().ToLowerInvariant();
            var valid = cat.Length > 0;
            foreach (var ch in cat)
            {
                if (!(ch is >= 'a' and <= 'z' || ch is >= '0' and <= '9' || ch == '-'))
                {
                    valid = false;
                    break;
                }
            }

            if (valid && seen.Add(cat))
            {
                result.Add(cat);
            }
        }

        return result;
    }

    private static bool LooksLikeIpOrCidr(string entry)
    {
        var slash = entry.IndexOf('/');
        if (slash > 0)
        {
            return IPAddress.TryParse(entry[..slash], out _) && int.TryParse(entry[(slash + 1)..], out _);
        }

        return IPAddress.TryParse(entry, out _);
    }

    private static string NormalizeRoutingDomain(string entry)
    {
        var d = entry;
        var scheme = d.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            d = d[(scheme + 3)..];
        }

        var slash = d.IndexOf('/');
        if (slash >= 0)
        {
            d = d[..slash];
        }

        return d.TrimStart('.').Trim().ToLowerInvariant();
    }

    private static string NormalizeTunStack(string? stack)
    {
        if (string.Equals(stack, "system", StringComparison.OrdinalIgnoreCase))
        {
            return "system";
        }

        if (string.Equals(stack, "gvisor", StringComparison.OrdinalIgnoreCase))
        {
            return "gvisor";
        }

        return "mixed";
    }

    // sing-box compares process_name exactly, upper and lower case included, so "Chrome.exe" in the list
    // would miss chrome.exe and that app would connect directly. On macOS browsers do their networking in
    // helper programs inside the app's bundle ("Google Chrome.app/.../Google Chrome Helper").
    private static string[] BuildAppPathPatterns(IReadOnlyList<string> names) =>
        names.Select(name => $@"(?i)(^|[\\/]){Regex.Escape(name)}($|\.app/)").ToArray();

    private static string[] BuildTorRelatedProcessNames()
    {
        if (OperatingSystem.IsWindows())
        {
            return
            [
                "tor.exe",
                // Arti engines: they make their own outbound connections (directly to guards when not
                // using bridges, or to the local PT when using bridges). Without these in the bypass
                // list, an Arti/ArtiHop TUN connection routes its own traffic back into the tunnel and
                // deadlocks before it can bootstrap.
                "arti.exe",
                "artihop.exe",
                "snowflake-client.exe",
                "lyrebird.exe",
                "obfs4proxy.exe",
                "conjure-client.exe",
                "webtunnel-client.exe",
                "dnstt-client.exe"
            ];
        }

        return
        [
            "tor",
            "arti",
            "artihop",
            "snowflake-client",
            "lyrebird",
            "obfs4proxy",
            "conjure-client",
            "webtunnel-client",
            "dnstt-client"
        ];
    }
}
