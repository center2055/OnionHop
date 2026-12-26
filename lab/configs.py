"""Builds the sing-box 1.14.9 configs of the experiment from env.json. Usage: configs.py env.json outdir

plan() follows the order of the rules in section 7a of the design. The keyword arguments switch single
rules off or change a value; that is how the counter tests are made."""
import json
import re
import sys

import oneplan

DNS_THROUGH_TOR = "1.1.1.1"          # only ever reached through the SOCKS port, never directly


def plan(env, default="tor", sites=(), resolve=True, strict=True, ipv6=True, fake_ttl=1, engine_rule=True,
         https_rule=True, udp_no_drop=True, sniff_literal=True, epoch=0, home=True, icmp_resolve=True,
         direct_udp_resolve=False, route_address=None, socks_port=19050, stale_reject=True, leave_prematch="bypass",
         nx_empty=True, proxy_port=None, short=True, stack="gvisor", dns_port=None, accept_blocked=False,
         one_route=False, refuse_unknown=True, at_question=False, old_block=False):
    a = dict(env["apps"])
    if not short:                    # only the long path of each program, without its 8.3 spelling
        a["tor"], a["blocked"] = a["tor"][:1], a["blocked"][:1]
    engine = env["engine"] + env["runner"] if engine_rule else env["runner"]
    fake4 = "198.18.%d.0/18" % 0 if epoch == 0 else "198.%d.%d.0/18" % (18 + (epoch * 64) // 256, (epoch * 64) % 256)
    fake6 = "fdfe:dcba:98%02x::/64" % epoch

    refuse = {"action": "reject", "no_drop": True} if udp_no_drop else {"action": "reject"}
    rules = [
        # 1. Tor, bridge programs, OnionHop itself (here also the programs of the test machine), by full path
        {"process_path": engine, "action": "route", "outbound": "direct"},
        # 2. DNS questions into the tunnel's own DNS part
        {"port": 53, "action": "hijack-dns"},
    ]
    if stale_reject:
        # fake addresses of an earlier start that a program still keeps
        rules.append(dict({"ip_cidr": ["198.18.0.0/15", "fdfe:dcba:9800::/40"]}, **refuse))
    if accept_blocked:
        # ends the first pass, so that the connection is taken first and closed afterwards
        rules.append({"process_path": a["blocked"], "network": ["tcp"], "action": "bypass"})
    # blocked programs, before the home network, so that they do not reach that either
    # OnionHop 3 has no "reject": it sends what is blocked to an outbound of the type "block"
    rules.append(dict({"process_path": a["blocked"]}, **({"action": "route", "outbound": "block"} if old_block else refuse)))
    rules.append({"ip_is_private": True, "action": "route", "outbound": "direct"})
    if sniff_literal:
        # only for connections to a bare address: a name is known already when a fake address was used
        rules.append({"ip_cidr": ["0.0.0.0/0", "::/0"], "port": [80, 443], "action": "sniff", "timeout": "300ms"})
    # one entry for each way of naming a Tor program: exact path, folder of an app, file name
    programs = (({"process_path": a["tor"]}, "tor-app1"), ({"process_path_regex": a["folder"]}, "tor-app2"), ({"process_name": a["name"]}, "tor-app3"))
    # 5. .onion, with the login of the program
    for match, outbound in programs:
        rules.append(dict(match, domain_suffix=[".onion"], network="tcp", action="route", outbound=outbound))
    rules.append({"domain_suffix": [".onion"], "network": "tcp", "action": "route", "outbound": "tor"})
    rules.append({"domain_suffix": [".onion"], "action": "reject"})

    sets = {}

    def site_rules(kinds, path):
        out = []
        for s in sites:
            if s["path"] != path or s["kind"] not in kinds:
                continue
            if s["kind"] == "domain":
                out.append({"domain_suffix": [s["value"]]})
            elif s["kind"] == "range":
                out.append({"ip_cidr": [s["value"]]})
            else:
                tag = ("geosite-" if s["kind"] == "category" else "geoip-") + s["value"]
                sets[tag] = {"type": "local", "tag": tag, "format": "binary", "path": env["srs"] + "\\" + tag + ".srs"}
                out.append({"rule_set": [tag]})
        action = {"action": "reject"} if path == "blocked" else {"action": "route", "outbound": "direct"}
        return [dict(o, **action) for o in out]

    # 6. by name and category, blocked before direct
    rules += site_rules(("domain", "category"), "blocked") + site_rules(("domain", "category"), "direct")
    # 7. only with a country or range rule: look the name up
    by_address = any(s["kind"] in ("country", "range") for s in sites)
    resolve = resolve and not at_question
    if by_address and resolve and leave_prematch == "bypass":
        # The first pass over the rules runs inside the one loop that carries every packet of the tunnel. A resolve
        # there stops all programs until the answer is in. This rule ends the first pass before the lookup.
        rules.append({"network": ["tcp", "udp"], "action": "bypass"})
    if by_address and resolve and leave_prematch == "sniff":
        rules.append({"network": ["tcp"], "action": "sniff", "timeout": "50ms"})
    if by_address and resolve:
        rules.append({"process_path": a["direct"], "action": "resolve", "server": "network"})
        rules.append({"process_path": a["direct"], "invert": True, "action": "resolve", "server": "through-tor"})
    # 8. by country and range, blocked before direct
    rules += site_rules(("country", "range"), "blocked") + site_rules(("country", "range"), "direct")
    # 9. direct programs
    if direct_udp_resolve:
        rules.append({"process_path": a["direct"], "network": "udp", "action": "resolve", "server": "network", "strategy": "ipv4_only"})
    rules.append({"process_path": a["direct"], "action": "route", "outbound": "direct"})
    # 10. per Tor program: UDP refused, then its own login
    for match, outbound in programs:
        rules.append(dict(dict(match, network="udp"), **refuse))
        rules.append(dict(match, action="route", outbound=outbound))
    if default == "direct" and refuse_unknown:
        # A program that closes its socket right after sending is not found any more. Without this rule its packet
        # would take the default way, and that is direct here.
        # "invert" turns a whole rule around, so "UDP and no known program" needs a rule made of two.
        rules.append(dict({"type": "logical", "mode": "and", "rules": [
            {"network": ["udp"]}, {"process_path_regex": ["."], "invert": True}]}, **refuse))
    # 11. everything else
    if default == "tor":
        rules.append(dict({"network": ["udp", "icmp"]}, **refuse))
    elif icmp_resolve:
        rules.append({"network": ["icmp"], "action": "resolve", "server": "network", "timeout": "2s"})

    def ask(match, server):
        """Asks this server. nx_empty turns "this name does not exist" into an empty answer."""
        if not nx_empty:
            return [dict(match, action="route", server=server)] if match else []
        return [dict(match, action="evaluate", server=server),
                dict(match, match_response=True, response_rcode="NXDOMAIN", action="predefined", rcode="NOERROR"),
                dict(match, action="respond")]

    dns_rules = []
    if home:
        dns_rules += ask({"domain_suffix": [".local", ".lan", "home.arpa"] + ([env["suffix"]] if env["suffix"] else [])}, "network")
        dns_rules += ask({"domain_regex": ["^[^.]+$"]}, "network")
    if https_rule:
        dns_rules.append({"query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR"})
    fake_rule = {"query_type": ["A", "AAAA"], "action": "route", "server": "fake"}
    if fake_ttl is not None:
        fake_rule["rewrite_ttl"] = fake_ttl
    if dns_port:
        fake_rule = {"query_type": ["A", "AAAA"], "action": "route", "server": "tor-dnsport"}
    if at_question and by_address:
        # Another way for country and range rules: decide when the name is asked. An address in one of the lists is
        # given out as it is and the rules by address decide. Every other name gets a fake address, so Tor keeps names.
        dns_rules.append(dict(fake_rule, domain_suffix=[".onion"]))
        by_name = [s["value"] for s in sites if s["kind"] == "domain"]
        lists = [("geosite-" if s["kind"] == "category" else "geoip-") + s["value"] for s in sites if s["kind"] in ("category", "country")]
        if by_name:
            dns_rules.append(dict(fake_rule, domain_suffix=by_name))
        if any(x.startswith("geosite-") for x in lists):
            dns_rules.append(dict(fake_rule, rule_set=[x for x in lists if x.startswith("geosite-")]))
        dns_rules.append({"query_type": ["AAAA"], "action": "predefined", "rcode": "NOERROR"})
        dns_rules.append({"query_type": ["A"], "action": "evaluate", "server": "through-tor", "timeout": "3s"})
        if any(x.startswith("geoip-") for x in lists):
            dns_rules.append({"query_type": ["A"], "match_response": True, "rule_set": sorted({x for x in lists if x.startswith("geoip-")}), "action": "respond"})
        ranges = [s["value"] for s in sites if s["kind"] == "range"]
        if ranges:
            dns_rules.append({"query_type": ["A"], "match_response": True, "ip_cidr": ranges, "action": "respond"})
    dns_rules.append(fake_rule)
    dns_rules += ask({}, "through-tor")

    fake = {"type": "fakeip", "tag": "fake", "inet4_range": fake4}
    if ipv6:
        fake["inet6_range"] = fake6
    tun = {
        "type": "tun", "tag": "tun-in", "interface_name": "@IFACE@",
        "address": ["172.19.0.1/30"] + (["fdfe:dcba:9876::1/126"] if ipv6 else []),
        "auto_route": True, "strict_route": strict, "stack": stack,
    }
    if route_address:
        tun["route_address"] = route_address
    elif not one_route:
        # Two halves instead of one default route: Windows leaves a default route whose gateway looks dead for the
        # default route of the real adapter, but it does not leave a more exact route.
        tun["route_address"] = ["0.0.0.0/1", "128.0.0.0/1"] + (["::/1", "8000::/1"] if ipv6 else [])
    route = {
        "auto_detect_interface": True,
        "default_domain_resolver": {"server": "network"},
        "rules": rules,
        "final": default,
    }
    if sets:
        route["rule_set"] = list(sets.values())
    inbounds = [tun]
    if proxy_port:                   # for .onion names from programs that use the proxy settings of Windows
        inbounds.append({"type": "mixed", "tag": "onion-in", "listen": "127.0.0.1", "listen_port": proxy_port})
    servers = [
        fake,
        {"type": "tcp", "tag": "through-tor", "server": DNS_THROUGH_TOR, "server_port": 53, "detour": "tor"},
        {"type": "local", "tag": "network"},
    ]
    if dns_port:                     # second plan: Tor itself hands out the addresses (AutomapHostsOnResolve)
        servers.append({"type": "udp", "tag": "tor-dnsport", "server": "127.0.0.1", "server_port": dns_port})
    return {
        "log": {"level": "debug", "timestamp": True, "output": "@LOG@"},
        "dns": {
            "servers": servers,
            "rules": dns_rules,
            "final": "through-tor",
        },
        "inbounds": inbounds,
        "outbounds": [
            {"type": "socks", "tag": "tor", "server": "127.0.0.1", "server_port": socks_port, "version": "5", "username": "rest", "password": "x"},
            {"type": "socks", "tag": "tor-app1", "server": "127.0.0.1", "server_port": socks_port, "version": "5", "username": "app1", "password": "x"},
            {"type": "socks", "tag": "tor-app2", "server": "127.0.0.1", "server_port": socks_port, "version": "5", "username": "app2", "password": "x"},
            {"type": "socks", "tag": "tor-app3", "server": "127.0.0.1", "server_port": socks_port, "version": "5", "username": "app3", "password": "x"},
            {"type": "direct", "tag": "direct"},
        ] + ([{"type": "block", "tag": "block"}] if old_block else []),
        "route": route,
    }


def main():
    with open(sys.argv[1], encoding="utf-8-sig") as f:
        env = json.load(f)
    de = env["countryIp"]            # an address in Germany, checked against the list before the run
    rng = env["rangeIp"]
    sites = [
        {"kind": "category", "value": "category-ads-all", "path": "blocked"},
        {"kind": "category", "value": "github", "path": "direct"},
        {"kind": "domain", "value": "both.example", "path": "direct"},
        {"kind": "domain", "value": "both.example", "path": "blocked"},
        {"kind": "domain", "value": "direct-ending.example", "path": "direct"},
        {"kind": "country", "value": "de", "path": "direct"},
        {"kind": "range", "value": rng + "/32", "path": "direct"},
        {"kind": "range", "value": "203.0.113.0/24", "path": "blocked"},
    ]
    sites_blocked = [
        {"kind": "country", "value": "de", "path": "direct"},
        {"kind": "country", "value": "de", "path": "blocked"},
    ]
    # The recommended plan as one piece (oneplan.py, the same file as in the lab for Linux). The names with "e1..." are fixed, because a rule or list holds them.
    final_sites = [
        {"kind": "category", "value": "category-ads-all", "path": "blocked"},
        {"kind": "domain", "value": "both.example", "path": "blocked"},
        {"kind": "domain", "value": "both.example", "path": "direct"},
        {"kind": "domain", "value": "e1namedirect.github.io", "path": "direct"},
        {"kind": "country", "value": "de", "path": "direct"},
        {"kind": "range", "value": rng + "/32", "path": "direct"},
        {"kind": "range", "value": "203.0.113.0/24", "path": "blocked"},
    ]
    a = env["apps"]
    final = {
        "system": "windows", "interface": "@IFACE@", "log": "@LOG@", "epoch": 6, "onion_port": 19081,
        "default": "tor", "socks": 19050, "dns": DNS_THROUGH_TOR, "lists": env["srs"], "sites": final_sites,
        "apps": [{"paths": a["tor"], "path": "tor", "login": "app1"}, {"regex": a["folder"][0], "path": "tor", "login": "app2"},
                 {"regex": r"(?i)(^|[\\/])" + re.escape(a["name"][0]) + "$", "path": "tor", "login": "app3"},
                 {"paths": a["direct"], "path": "direct"}, {"paths": a["blocked"], "path": "blocked"}],
        "engine": env["engine"], "engine_udp": True, "lab_direct": env["runner"],
        "engine_names": ["e1fronta.github.io", "e1frontb.github.io", "e1frontc.github.io"],
        "check": {"name": "e1check.names.example", "port": 80, "login": "check"},
        "search": [env["suffix"]] if env["suffix"] else [], "switch_port": 19090, "switch_secret": "lab",
    }
    configs = {
        "final-whole": oneplan.build(final),
        "final-both": oneplan.build({**final, "sites": sites_blocked}),
        "final-some": oneplan.build({**final, "default": "direct"}),
        "final-some-open": oneplan.build({**final, "default": "direct", "test_unknown_open": True}),
        "final-plain": oneplan.build({**final, "sites": final_sites[:4]}),       # no country, no range
        "final-attached": oneplan.build({**final, "sites": final_sites[:4], "attached": env["lanRoutes"]}),
        "final-front": oneplan.build({**final, "test_dns": "front"}),
        "final-late": oneplan.build({**final, "test_dns": "late"}),
        "final-real": oneplan.build({**final, "socks": 19150, "sites": final_sites[:1] + final_sites[4:5], "engine_names": ["@ENGINENAMES@"],
                                         "check": {"name": "www.example.org", "port": 80, "login": "check"}}),
        "whole": plan(env),
        "whole-loose": plan(env, strict=False, nx_empty=False),
        "whole-noengine": plan(env, engine_rule=False),
        "whole-nohttps": plan(env, https_rule=False, sniff_literal=False, short=False),
        "whole-drop": plan(env, udp_no_drop=False),
        "whole-v4only": plan(env, ipv6=False),
        "whole-nonx": plan(env, nx_empty=False),
        "whole-proxy": plan(env, proxy_port=19081),
        "whole-mixed": plan(env, stack="mixed"),
        "whole-system": plan(env, stack="system"),
        "whole-one": plan(env, one_route=True),
        "whole-one-mixed": plan(env, stack="mixed", one_route=True),
        "whole-one-accept": plan(env, stack="mixed", accept_blocked=True, one_route=True),
        "old-mixed": plan(env, stack="mixed", one_route=True, old_block=True),
        "old-gvisor": plan(env, one_route=True, old_block=True),
        "sites": plan(env, sites=sites),
        "sites-ask": plan(env, sites=sites, at_question=True),
        "sites-inloop": plan(env, sites=sites, leave_prematch=None),
        "sites-sniff": plan(env, sites=sites, leave_prematch="sniff"),
        "sites-noresolve": plan(env, sites=sites, resolve=False, sniff_literal=False),
        "sites-blocked": plan(env, sites=sites_blocked),
        "some": plan(env, default="direct"),
        "some-unknown": plan(env, default="direct", refuse_unknown=False),
        "some-noicmp": plan(env, default="direct", icmp_resolve=False),
        "lan-routed": plan(env, route_address=["0.0.0.0/1", "128.0.0.0/1", "::/1", "8000::/1"] + env["lanRoutes"]),
        "ttl600": plan(env, fake_ttl=None),
        "ttl1": plan(env, fake_ttl=1),
        "ttl0": plan(env, fake_ttl=0),
        "epoch1": plan(env, epoch=1),
        "real": plan(env, sites=[{"kind": "country", "value": "de", "path": "direct"}], socks_port=19150, proxy_port=19081),
        "real-ask": plan(env, sites=[{"kind": "country", "value": "de", "path": "direct"}], socks_port=19150, proxy_port=19081, at_question=True),
        "real-inloop": plan(env, sites=[{"kind": "country", "value": "de", "path": "direct"}], socks_port=19150, leave_prematch=None),
        "real-plain": plan(env, socks_port=19150),
        "real-second": plan(env, socks_port=19150, dns_port=19153),
    }
    for name, config in configs.items():
        with open(sys.argv[2] + "/" + name + ".json", "w", encoding="utf-8") as f:
            json.dump(config, f, indent=2, ensure_ascii=False)


main()
