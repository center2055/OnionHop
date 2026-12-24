using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Tor;
using Xunit;

namespace OnionHopV3.Tests.Tor;

public sealed class TorBridgeManagerTests
{
    private static readonly object BundledWebTunnelLock = new();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "OnionHopV3.Tests", Path.GetRandomFileName());
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task GetBridgeLinesAsync_preserves_webtunnel_endpoint_in_custom_lines()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "webtunnel",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                CustomBridges = "webtunnel [2001:db8:e524:683e:fb8d:e6ee:79c0:f397]:443 DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57 url=https://np601p22.xoomlia.com/hlmb69xo/ ver=0.0.3"
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Single(lines);
            Assert.Contains("webtunnel [2001:db8:e524:683e:fb8d:e6ee:79c0:f397]:443 ", lines[0]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void TryLoadBundledBridgeLines_preserves_webtunnel_endpoint()
    {
        var dir = CreateTempDir();
        try
        {
            var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
            Directory.CreateDirectory(ptDir);
            var bundledPath = Path.Combine(ptDir, "bridges-webtunnel.txt");
            File.WriteAllText(
                bundledPath,
                "webtunnel [2001:db8:e524:683e:fb8d:e6ee:79c0:f397]:443 DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57 url=https://np601p22.xoomlia.com/hlmb69xo/ ver=0.0.3");

            var manager = new TorBridgeManager(dir);
            var method = typeof(TorBridgeManager).GetMethod(
                "TryLoadBundledBridgeLines",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            var lines = method!.Invoke(manager, ["webtunnel", (System.Action<string>)(_ => { })]);
            var typedLines = Assert.IsAssignableFrom<IReadOnlyList<string>>(lines);

            Assert.Single(typedLines);
            Assert.Contains("webtunnel [2001:db8:e524:683e:fb8d:e6ee:79c0:f397]:443 ", typedLines[0]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void GetClientTransportPlugins_restores_webtunnel_client_from_bundle()
    {
        lock (BundledWebTunnelLock)
        {
            var dir = CreateTempDir();
            var bundledPtDir = Path.Combine(AppContext.BaseDirectory, "tor", "pluggable_transports");
            var bundledClient = Path.Combine(bundledPtDir, PlatformHelper.WebTunnelClientBinaryName);
            var hadBundledClient = File.Exists(bundledClient);
            byte[]? originalContent = null;

            try
            {
                if (hadBundledClient)
                {
                    originalContent = File.ReadAllBytes(bundledClient);
                }
                else
                {
                    Directory.CreateDirectory(bundledPtDir);
                }

                File.WriteAllText(bundledClient, "test-webtunnel-client");

                var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
                Directory.CreateDirectory(ptDir);

                var manager = new TorBridgeManager(dir);
                var options = new OnionHopConnectOptions
                {
                    SelectedBridgeType = "webtunnel"
                };

                var plugins = manager.GetClientTransportPlugins(
                    options,
                    ["webtunnel 198.51.100.20:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://example.test/ ver=0.0.3"],
                    Path.Combine(dir, "tor"),
                    null,
                    _ => { });

                var restoredClient = Path.Combine(ptDir, PlatformHelper.WebTunnelClientBinaryName);
                Assert.Single(plugins);
                Assert.True(File.Exists(restoredClient));
                Assert.Equal("test-webtunnel-client", File.ReadAllText(restoredClient));
            }
            finally
            {
                try
                {
                    if (hadBundledClient && originalContent != null)
                    {
                        File.WriteAllBytes(bundledClient, originalContent);
                    }
                    else if (File.Exists(bundledClient))
                    {
                        File.Delete(bundledClient);
                    }
                }
                catch
                {
                }

                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_offline_only_uses_community_file_and_strips_alias()
    {
        var dir = CreateTempDir();
        try
        {
            var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
            Directory.CreateDirectory(ptDir);
            var offlinePath = Path.Combine(ptDir, "bridges-community-obfs4.txt");
            File.WriteAllText(
                offlinePath,
                "obfs4 1.2.3.4:443 74FAD13168806246602538555B5521A0383A1875 cert=ssH+9rP8dG2NLDN2XuFw63hIO/9MNNinLmxQDpVa+7kTOa9/m+tGWT1SmSYpQ9uTBGa6Hw iat-mode=0 - DemoName");

            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "obfs4",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceOfflineOnly
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Single(lines);
            Assert.StartsWith("obfs4 ", lines[0]);
            Assert.DoesNotContain(" - ", lines[0]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_bridge_service_only_does_not_use_offline_files()
    {
        var dir = CreateTempDir();
        try
        {
            var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
            Directory.CreateDirectory(ptDir);
            var offlinePath = Path.Combine(ptDir, "bridges-community-custom.txt");
            File.WriteAllText(offlinePath, "obfs4 1.2.3.4:443 74FAD13168806246602538555B5521A0383A1875 cert=abc iat-mode=0");

            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "custom",
            BridgeSourceMode = OnionHopConnectOptions.BridgeSourceOnlineOnly
        };

        var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

        Assert.Empty(lines);
        Assert.Equal("No usable bridge lines were fetched from the Tor bridge service.", manager.BridgeValidationMessage);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_vanilla_custom_lines_do_not_require_transport_plugins()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "vanilla",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                CustomBridges = "8.8.8.8:443 74FAD13168806246602538555B5521A0383A1875"
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);
            var plugins = manager.GetClientTransportPlugins(options, lines, Path.Combine(dir, "tor"), null, _ => { });

            Assert.Single(lines);
            Assert.StartsWith("8.8.8.8:443 ", lines[0]);
            Assert.Empty(plugins);
            Assert.False(TorBridgeManager.BridgeLinesNeedClientTransportPlugins(lines));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // With the "Automatic" bridge type each attempt carries a type, snowflake first. A custom list
    // keeps its own transports: its lines without a transport name became "snowflake ..." before.
    [Fact]
    public async Task GetBridgeLinesAsync_custom_lines_do_not_take_the_automatic_attempts_type()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            const string obfs4 = "obfs4 85.93.216.115:38450 9A8D5E1C4F6B2A3D7E0F1C2B3A4D5E6F7A8B9C0D cert=c5uFtRe1kVv2D8LwGmY3QzpWqPx7Hn0aJbSdKfUi9oTrEyNlMhXgCvBjA4s6Z1eRtYuIoPwQ iat-mode=0";
            const string vanilla = "8.8.8.8:443 74FAD13168806246602538555B5521A0383A1875";
            const string obfs4WithoutName = "88.87.54.244:8080 1B2C3D4E5F60718293A4B5C6D7E8F90A1B2C3D4E cert=Qw1Er2Ty3Ui4Op5As6Df7Gh8Jk9Lz0Xc1Vb2Nm3Qw4Er5Ty6Ui7Op8As9Df0Gh1Jk2Lz3Xc4Vb5Nm iat-mode=0";
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "snowflake",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                CustomBridges = string.Join("\n", obfs4, vanilla, obfs4WithoutName)
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Contains(obfs4, lines);
            Assert.Contains(vanilla, lines);
            Assert.Contains("obfs4 " + obfs4WithoutName, lines);
            Assert.DoesNotContain(lines, line => line.StartsWith("snowflake", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Theory]
    [InlineData("1.2.3.4:443 9A8D5E1C4F6B2A3D7E0F1C2B3A4D5E6F7A8B9C0D cert=abc iat-mode=0", "obfs4")]
    [InlineData("[2001:db8::1]:443 DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57 url=https://example.com/x/ ver=0.0.3", "webtunnel")]
    [InlineData("192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B28 url=https://b/ fronts=a.com,b.com ice=stun:x utls-imitate=hellorandomizedalpn", "snowflake")]
    [InlineData("8.8.8.8:443 74FAD13168806246602538555B5521A0383A1875", null)]
    [InlineData("8.8.8.8:443", null)]
    public void A_bridge_lines_transport_is_told_by_its_parameters(string line, string? expected)
    {
        Assert.Equal(expected, TorBridgeManager.InferTransportFromParameters(line));
    }

    [Fact]
    public async Task GetBridgeLinesAsync_custom_vanilla_lines_stay_vanilla()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "custom",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                CustomBridges = "8.8.8.8:443 74FAD13168806246602538555B5521A0383A1875"
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);
            var plugins = manager.GetClientTransportPlugins(options, lines, Path.Combine(dir, "tor"), null, _ => { });

            Assert.Single(lines);
            Assert.Equal("8.8.8.8:443 74FAD13168806246602538555B5521A0383A1875", lines[0]);
            Assert.Empty(plugins);
            Assert.False(TorBridgeManager.BridgeLinesNeedClientTransportPlugins(lines));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_offline_mode_ignores_saved_custom_lines()
    {
        // Issue #70: a filled custom-bridges box must no longer override an explicitly chosen
        // non-custom source.
        var dir = CreateTempDir();
        try
        {
            var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
            Directory.CreateDirectory(ptDir);
            File.WriteAllText(
                Path.Combine(ptDir, "bridges-obfs4.txt"),
                "obfs4 1.2.3.4:443 74FAD13168806246602538555B5521A0383A1875 cert=abc iat-mode=0");

            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "obfs4",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceOfflineOnly,
                CustomBridges = "obfs4 9.9.9.9:443 AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA cert=zzz iat-mode=0"
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Single(lines);
            Assert.DoesNotContain(lines, line => line.Contains("9.9.9.9"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_custom_mode_with_empty_box_returns_nothing_with_message()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "obfs4",
                BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                CustomBridges = null
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Empty(lines);
            Assert.NotNull(manager.BridgeValidationMessage);
            Assert.Contains("Custom list", manager.BridgeValidationMessage, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SnowflakeAmpCache_goes_on_the_bridge_line_not_a_cli_flag()
    {
        // Issue #71: AMP cache must be an ampcache= param on the snowflake bridge line, NOT a
        // -ampcache flag on the plugin exec line (lyrebird rejects that flag and exits with status 2).
        var options = new OnionHopConnectOptions { UseSnowflakeAmp = true };
        var lines = new[]
        {
            "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://example.test/ fronts=a.test",
            "obfs4 1.2.3.4:443 ABC cert=x iat-mode=0"
        };

        var result = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(options, lines, _ => { });

        Assert.Contains("ampcache=https://cdn.ampproject.org/", result[0]);
        Assert.DoesNotContain("-ampcache", result[0]);   // never the CLI flag form
        Assert.Equal(lines[1], result[1]);               // obfs4 line untouched
    }

    [Fact]
    public void SnowflakeAmpCache_does_not_double_apply_or_run_when_disabled()
    {
        var withAmp = new[] { "snowflake 192.0.2.3:80 ABC url=https://b.test/ ampcache=https://existing.test/" };
        var kept = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(new OnionHopConnectOptions { UseSnowflakeAmp = true }, withAmp, _ => { });
        Assert.Equal(withAmp[0], kept[0]);   // already has ampcache= -> left as-is

        var plain = new[] { "snowflake 192.0.2.3:80 ABC url=https://b.test/" };
        var off = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(new OnionHopConnectOptions { UseSnowflakeAmp = false }, plain, _ => { });
        Assert.Equal(plain[0], off[0]);      // AMP disabled -> unchanged
    }

    [Fact]
    public void GetClientTransportPlugins_runs_webtunnel_through_lyrebird_with_an_upstream_proxy()
    {
        // #88: webtunnel-client answers Tor's outgoing-proxy setup with "proxy is not supported" and
        // Tor drops the transport; lyrebird carries webtunnel through the proxy.
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "webtunnel",
                UpstreamProxyEnabled = true,
                UpstreamProxyHost = "127.0.0.1",
                UpstreamProxyPort = 1080
            };

            var plugins = manager.GetClientTransportPlugins(
                options,
                ["webtunnel 198.51.100.20:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://example.test/ ver=0.0.3"],
                Path.Combine(dir, "tor"),
                null,
                _ => { });

            var plugin = Assert.Single(plugins);
            Assert.StartsWith("ClientTransportPlugin webtunnel exec ", plugin);
            Assert.Contains(PlatformHelper.LyrebirdBinaryName, plugin);
            Assert.DoesNotContain(PlatformHelper.WebTunnelClientBinaryName, plugin);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SnowflakeAmpCache_routes_the_broker_through_google_instead_of_the_cdn77_fronts()
    {
        // The AMP rendezvous only works fronted as www.google.com with the broker's own URL. Keeping
        // the default line's CDN77 url/fronts and just adding ampcache= made every broker request fail.
        var line = "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 " +
                   "url=https://1098762253.rsc.cdn77.org/ fronts=app.datapacket.com,www.datapacket.com ice=stun:stun.l.google.com:19302 utls-imitate=hellorandomizedalpn";

        var amp = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(new OnionHopConnectOptions { UseSnowflakeAmp = true }, [line], _ => { })[0];

        Assert.Equal(
            "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 " +
            "ice=stun:stun.l.google.com:19302 utls-imitate=hellorandomizedalpn " +
            "url=https://snowflake-broker.torproject.net/ ampcache=https://cdn.ampproject.org/ front=www.google.com",
            amp);
    }

    [Fact]
    public void SnowflakeAmpCache_leaves_an_sqs_rendezvous_alone()
    {
        var sqs = new[] { "snowflake 192.0.2.5:80 ABC sqsqueue=https://sqs.us-east-2.amazonaws.com/1/snowflake-broker sqscreds=x" };
        var result = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(new OnionHopConnectOptions { UseSnowflakeAmp = true }, sqs, _ => { });
        Assert.Equal(sqs[0], result[0]);
    }

    [Fact]
    public async Task GetBridgeLinesAsync_uses_tors_lines_for_the_country_as_they_are()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var snowflakeA = "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://1098762253.rsc.cdn77.org fronts=www.phpmyadmin.net,cdn.zk.mk";
            var snowflakeB = "snowflake 192.0.2.5:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 sqsqueue=https://sqs.us-east-2.amazonaws.com/1/snowflake-broker sqscreds=x";
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "snowflake",
                CensorshipCountryCode = "cn",
                // Lines for other transports in the same field are not this attempt's business.
                CountryBridgeLines = string.Join("\n", snowflakeA, snowflakeB, "meek_lite 192.0.2.20:80 url=https://x.test front=y.test"),
                // Tor's lines already use the rendezvous that works in the country: no AMP rewrite.
                UseSnowflakeAmp = true
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Equal(new[] { snowflakeA, snowflakeB }.OrderBy(l => l), lines.OrderBy(l => l));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task GetBridgeLinesAsync_country_meek_lite_lines_count_as_meek()
    {
        var dir = CreateTempDir();
        try
        {
            var manager = new TorBridgeManager(dir);
            var meek = "meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net utls=HelloRandomizedALPN";
            var options = new OnionHopConnectOptions
            {
                SelectedBridgeType = "meek",
                CensorshipCountryCode = "tm",
                CountryBridgeLines = meek
            };

            var lines = await manager.GetBridgeLinesAsync(options, null, _ => { }, CancellationToken.None);

            Assert.Equal(meek, Assert.Single(lines));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void GetBridgeTypeKeys_includes_conjure_when_transport_exists()
    {
        var config = new PluggableTransportConfig
        {
            PluggableTransports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["conjure"] = "ClientTransportPlugin conjure exec pluggable_transports\\lyrebird.exe"
            },
            Bridges = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["obfs4"] = ["obfs4 1.2.3.4:443 74FAD13168806246602538555B5521A0383A1875 cert=abc iat-mode=0"],
                ["meek"] = ["meek_lite 192.0.2.20:80 url=https://example.test front=www.example.test"]
            }
        };

        var keys = TorBridgeManager.GetBridgeTypeKeys(config);

        Assert.Contains(keys, key => string.Equals(key, "conjure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, key => string.Equals(key, "vanilla", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, key => string.Equals(key, "custom", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("custom", Assert.Single(keys.Skip(Math.Max(0, keys.Count - 1))));
    }

    [Fact]
    public void NormalizeClientTransportPlugin_quotes_executable_paths_with_spaces()
    {
        var plugin = "ClientTransportPlugin snowflake exec /Users/test/Library/Application Support/OnionHop/tor/pluggable_transports/lyrebird -ampcache https://cdn.ampproject.org/";

        var normalized = TorBridgeManager.NormalizeClientTransportPlugin(plugin);

        Assert.Equal(
            "ClientTransportPlugin snowflake exec \"/Users/test/Library/Application Support/OnionHop/tor/pluggable_transports/lyrebird\" -ampcache https://cdn.ampproject.org/",
            normalized);
    }

    [Fact]
    public void NormalizeClientTransportPlugin_preserves_already_quoted_executable_paths()
    {
        var plugin = "ClientTransportPlugin webtunnel exec \"/Users/test/Library/Application Support/OnionHop/tor/pluggable_transports/webtunnel-client\" -url https://example.test/";

        var normalized = TorBridgeManager.NormalizeClientTransportPlugin(plugin);

        Assert.Equal(plugin, normalized);
    }

    [Fact]
    public void NormalizeClientTransportPlugin_collapses_windows_space_paths_to_short_form()
    {
        // Tor's ClientTransportPlugin parser splits the line on whitespace and ignores quotes, so a
        // path with a space (e.g. a Windows user folder "C:\Users\First Last\...") must come out as
        // a space-free token. On Windows we collapse it to its 8.3 short form and emit it unquoted.
        if (!OperatingSystem.IsWindows())
        {
            return; // Short-path collapse is a Windows-only concern.
        }

        var root = Path.Combine(Path.GetTempPath(), "OnionHop Space Test " + Guid.NewGuid().ToString("N"));
        var ptDir = Path.Combine(root, "pluggable transports");
        Directory.CreateDirectory(ptDir);
        var exePath = Path.Combine(ptDir, "webtunnel-client.exe");
        File.WriteAllText(exePath, "stub");

        try
        {
            var normalized = TorBridgeManager.NormalizeClientTransportPlugin(
                $"ClientTransportPlugin webtunnel exec {exePath}");

            var shortExe = TorBridgeManager.MakeExecutablePathTokenSafe(exePath);
            if (shortExe.IndexOf(' ') < 0)
            {
                // 8.3 short names available (the common case): unquoted, space-free token.
                Assert.Equal($"ClientTransportPlugin webtunnel exec {shortExe}", normalized);
                Assert.DoesNotContain('"', normalized);
                var execPart = normalized[(normalized.IndexOf(" exec ", StringComparison.Ordinal) + " exec ".Length)..];
                Assert.DoesNotContain(' ', execPart);
            }
            else
            {
                // 8.3 disabled on this volume: best-effort quoting fallback (unchanged behavior).
                Assert.Equal($"ClientTransportPlugin webtunnel exec \"{exePath}\"", normalized);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NormalizeClientTransportPlugin_symlinks_space_paths_on_unix()
    {
        // On macOS/Linux there is no 8.3 short path, and the data dir
        // ("~/Library/Application Support/OnionHop/...") contains a space. The exec token must still
        // come out space-free and unquoted, via a symlink in the temp dir pointing at the binary.
        if (OperatingSystem.IsWindows())
        {
            return; // Windows uses the 8.3 short-path branch (covered above).
        }

        if (Path.GetTempPath().IndexOf(' ') >= 0)
        {
            return; // Cannot produce a space-free link if even the temp dir has a space.
        }

        var root = Path.Combine(Path.GetTempPath(), "OnionHop Space Test " + Guid.NewGuid().ToString("N"));
        var ptDir = Path.Combine(root, "pluggable transports");
        Directory.CreateDirectory(ptDir);
        var exePath = Path.Combine(ptDir, "webtunnel-client");
        File.WriteAllText(exePath, "stub");

        try
        {
            var normalized = TorBridgeManager.NormalizeClientTransportPlugin(
                $"ClientTransportPlugin webtunnel exec {exePath}");

            var execPart = normalized[(normalized.IndexOf(" exec ", StringComparison.Ordinal) + " exec ".Length)..];
            Assert.DoesNotContain(' ', execPart);   // space-free token
            Assert.DoesNotContain('"', normalized); // unquoted

            // The token is a symlink that resolves back to the real binary.
            var resolved = File.ResolveLinkTarget(execPart, returnFinalTarget: true)?.FullName ?? execPart;
            Assert.Equal(exePath, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            try { File.Delete(Path.Combine(Path.GetTempPath(), "onionhop-pt", "webtunnel-client")); } catch { }
        }
    }

    [Theory]
    [InlineData("ClientTransportPlugin obfs4 exec /var/folders/x/T/onionhop-pt/lyrebird", "obfs4", "/var/folders/x/T/onionhop-pt/lyrebird")]
    [InlineData("obfs4 exec /tmp/onionhop-pt/lyrebird", "obfs4", "/tmp/onionhop-pt/lyrebird")]
    [InlineData("ClientTransportPlugin obfs4,meek_lite exec /tmp/lyrebird", "obfs4,meek_lite", "/tmp/lyrebird")]
    [InlineData("ClientTransportPlugin webtunnel exec \"C:\\Program Files\\OnionHop\\webtunnel-client.exe\"", "webtunnel", "C:\\Program Files\\OnionHop\\webtunnel-client.exe")]
    public void TryParsePluginLineForPreflight_extracts_transports_and_exec(string line, string expectedTransports, string expectedExec)
    {
        var ok = TorBridgeManager.TryParsePluginLineForPreflight(line, out var transports, out var execPath);

        Assert.True(ok);
        Assert.Equal(expectedTransports, transports);
        Assert.Equal(expectedExec, execPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("obfs4 1.2.3.4:443 cert=z")] // a bridge line, not a plugin line - no " exec "
    [InlineData("ClientTransportPlugin obfs4")]
    public void TryParsePluginLineForPreflight_rejects_lines_without_exec(string line)
    {
        Assert.False(TorBridgeManager.TryParsePluginLineForPreflight(line, out _, out _));
    }

    [Theory]
    [InlineData("meek", true)]
    [InlineData("meek-azure", true)]
    [InlineData("snowflake", false)]
    public void A_meek_lite_line_is_for_both_names_of_meek(string bridgeType, bool expected)
    {
        Assert.Equal(expected, TorBridgeManager.IsLineForBridgeType(
            "meek_lite 192.0.2.20:80 url=https://example.org front=example.org", bridgeType));
    }
}
