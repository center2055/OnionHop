"""Turns a plan (the later RoutingPlan and NamePlan) into a sing-box 1.14.9 configuration.

This is the order of section 7a. Every key of the plan that starts with "no_" or changes a default exists for a counter test.
"""
import re

ENGINE = ["/opt/onionhop/tor/faketor", "/opt/onionhop/tor/tor", "/opt/onionhop/tor/pluggable_transports/bridgeprog"]
FAKE4_ALL, FAKE6_ALL = "198.18.0.0/15", "fd6f:6e69:6f6e::/48"
TUN4, TUN6 = "172.19.0.1/30", "fdfe:dcba:9876::1/126"
HOME_SUFFIXES = [".local", ".lan", ".home.arpa"]
# At most one ordinary label in front of a home suffix, and any number of service labels such as _ipp._tcp.
HOME_LABELS = r"^(_[^.]+\.)*([^_.][^.]*\.)?(_[^.]+\.)*"
HOME_REVERSE = [".10.in-addr.arpa", ".168.192.in-addr.arpa", ".254.169.in-addr.arpa"] + [f".{n}.172.in-addr.arpa" for n in range(16, 32)] \
    + [".c.f.ip6.arpa", ".d.f.ip6.arpa", ".8.e.f.ip6.arpa"]


MARK = 0x4F48
CHECK = "e1check.web.example"        # stands for the site that OnionHop asks itself
# What the experiment recommends. Everything else in this file that can be switched exists for the comparison.
RECOMMENDED = {"country": "dns4", "gate": True, "mark": MARK, "blocked_before_home": True, "engine_names": ["fronted.front.example"], "log": "debug"}


def fake4(epoch):
    """Eight ranges of 16,384 addresses inside 198.18.0.0/15, which nobody uses on the internet."""
    return f"198.{18 + (epoch >> 2 & 1)}.{(epoch & 3) * 64}.0/18"


def fake6(epoch):
    return f"fd6f:6e69:6f6e:{epoch:x}::/64"


def both(*rules, **action):
    return {"type": "logical", "mode": "and", "rules": list(rules), **action}


def one(options):
    """The plan that serves Windows and Linux (oneplan.py), with the lists and programs of this lab."""
    import oneplan
    get = options.get
    sites = [{"kind": k, "value": v, "path": p, **({"tag": v} if k in ("category", "country") else {})} for k, v, p in [
        ("domain", "siteb.example", "blocked"), ("domain", "both.example", "blocked"), ("domain", "both.example", "direct"), ("domain", "sited.example", "direct"),
        ("category", "lab-ads", "blocked"), ("category", "lab-catd", "direct"), *[("category", c, "blocked") for c in get("real_categories", [])],
        *([] if get("country", "dns4") == "none" else [
            ("country", "lab-yy", "blocked"), ("country", "lab-both", "blocked"), ("country", "lab-xx", "direct"), *[("country", c, "direct") for c in get("real_countries", [])],
            ("range", "45.10.30.0/24", "blocked"), ("range", "2001:db8:11::/48", "blocked"), ("range", "45.10.20.0/24", "direct"), ("range", "2001:db8:10::/48", "direct")])]]
    apps = [{"paths": ["/opt/apps/torapp"], "path": "tor", "login": "app1"}, {"paths": ["/opt/apps/directapp"], "path": "direct"},
            {"regex": r"(?i)(^|[\\/])NamedApp$", "path": "direct"}, {"paths": ["/opt/apps/blockedapp"], "path": "blocked"}]
    return oneplan.build({
        "system": "linux", "default": "tor" if get("coverage", "whole") == "whole" else "direct", "apps": apps, "sites": sites, "lists": "/opt/lab/lists",
        "engine": ENGINE, "engine_udp": get("engine_udp", True), "engine_names": ["fronted.front.example"], "check": get("check", {"name": CHECK, "port": 80, "login": "check"}),
        "search": ["corp.internal"], "socks": 19050, "dns": get("tor_dns", "9.9.9.9"), "mark": MARK, "switch_port": 19090, "switch_secret": "lab", "epoch": get("epoch", 6),
        **{k: options[k] for k in ("test_dns", "test_unknown_open") if k in options}})


def build(plan):
    if plan.get("one"):
        return one(plan)
    get = plan.get
    whole = get("coverage", "whole") == "whole"
    ipv6 = get("ipv6", True)
    ttl = get("ttl", 5)
    tor_apps = get("tor_apps", {"/opt/apps/torapp": "app1"})      # path -> login
    direct_apps = get("direct_apps", ["/opt/apps/directapp"])
    direct_names = get("direct_names", ["NamedApp"])
    blocked_apps = get("blocked_apps", ["/opt/apps/blockedapp"])
    country = get("country", "none")                              # none, forgotten, resolve, resolve_sniff, dns
    refuse = {"action": "reject"} if get("no_no_drop") else {"action": "reject", "no_drop": True}

    direct = [{"process_path": direct_apps}]
    if direct_names:
        direct.append({"process_path_regex": [rf"(?i)(^|[\\/]){re.escape(n)}$" for n in direct_names]})
    is_direct = {"type": "logical", "mode": "or", "rules": direct}
    not_direct = {"type": "logical", "mode": "or", "rules": direct, "invert": True}
    is_tor = {"process_path": list(tor_apps)}
    on_tor = not_direct if whole else is_tor                      # the programs whose traffic belongs to Tor

    sets = {}

    def use(*names):
        for name in names:
            sets[name] = {"type": "local", "tag": name, "format": "binary", "path": f"/opt/lab/lists/{name}.srs"}
        return list(names)

    # --- connections ---
    rules = []
    if not get("no_old_range_rule"):
        rules.append({"ip_cidr": [FAKE4_ALL, FAKE6_ALL], **refuse})
    if not get("no_engine_rule"):
        rules.append({"process_path": ENGINE, "outbound": "direct"})
    if get("blocked_before_dns"):
        rules.append({"process_path": blocked_apps, **refuse})
    rules.append({"port": 53, "action": "hijack-dns"})
    if blocked_apps and get("blocked_before_home"):
        rules.append({"process_path": blocked_apps, **refuse})
    rules.append({"ip_is_private": True, **({"outbound": "direct"} if get("local", True) else refuse)})
    if blocked_apps and not get("blocked_before_home"):
        rules.append({"process_path": blocked_apps, **refuse})
    onion = {"domain_suffix": [".onion"]}
    if not get("no_onion_rule"):
        rules.append({**onion, "network": ["udp"], **refuse})
        for path, login in tor_apps.items():
            rules.append({**onion, "process_path": [path], "outbound": "tor-" + login})
        rules.append({**onion, "outbound": "tor"})
    if get("sniff_real"):
        # Programs with their own encrypted DNS come with a real address. Only for them the name is read from the first packet.
        rules.append({"ip_version": 4, "network": ["tcp"], "port": [80, 443], "action": "sniff", "sniffer": ["tls", "http"]})
        rules.append({"ip_version": 6, "network": ["tcp"], "port": [80, 443], "action": "sniff", "sniffer": ["tls", "http"]})
    if get("names", True):
        blocked_first = [
            {"domain_suffix": ["siteb.example", "both.example"], **refuse},
            {"rule_set": use("lab-ads", *get("real_categories", [])), **refuse},
        ]
        direct_after = [
            {"domain_suffix": ["sited.example", "both.example"], "outbound": "direct"},
            {"rule_set": use("lab-catd"), "outbound": "direct"},
        ]
        rules += direct_after + blocked_first if get("direct_before_blocked") else blocked_first + direct_after
    if country in ("resolve", "resolve_sniff"):
        rules.append(both(on_tor, {"network": ["udp", "icmp"]}, **refuse))
        if country == "resolve_sniff":
            # Ends the check of the first packet, so that the lookup below does not hold up the whole tunnel.
            rules.append({"network": ["tcp"], "action": "sniff", "sniffer": ["bittorrent"], "timeout": get("sniff_timeout", "1ms")})
        by_network = both(is_direct, {"network": ["tcp"]}) if country == "resolve_sniff" and not get("udp_resolve") else is_direct
        rules.append({**by_network, "action": "resolve", "server": "network"})
        rules.append({**(not_direct if whole else is_tor), "action": "resolve", "server": "tor-dns"} if not get("resolve_for_all")
                     else {"action": "resolve", "server": "tor-dns"})
    if country != "none":
        rules += [
            {"rule_set": use("lab-yy", "lab-both"), **refuse},
            {"ip_cidr": ["45.10.30.0/24", "2001:db8:11::/48"], **refuse},
            {"rule_set": use("lab-xx", *get("real_countries", [])), "outbound": "direct"},
            {"ip_cidr": ["45.10.20.0/24", "2001:db8:10::/48"], "outbound": "direct"},
        ]
    rules.append({**is_direct, "outbound": "direct"})
    for path, login in tor_apps.items():
        if not get("no_udp_rule"):
            rules.append({"process_path": [path], "network": ["udp", "icmp"], **refuse})
        rules.append({"process_path": [path], "outbound": "tor-" + login})
    if whole and not get("no_udp_rule"):
        rules.append({"network": ["udp", "icmp"], **refuse})

    # --- names ---
    names = []
    if not get("no_engine_rule"):
        names.append({"process_path": ENGINE, "server": "network"})
    if get("engine_names"):
        # Front names of the bridges. Needed where the system asks for all programs, so that the program is not known.
        names.append({"domain": get("engine_names"), "server": "network"})
    if blocked_apps:
        names.append({"process_path": blocked_apps, "action": "reject", "no_drop": True})
    if not get("no_home_rule"):
        suffixes = HOME_SUFFIXES + ["." + s for s in get("search", ["corp.internal"])]
        names.append({"domain_regex": [r"^[^.]+$"], "server": "network"})
        if get("home_deep"):
            names.append({"domain_suffix": suffixes, "server": "network"})
        else:
            # The C library tries "www.site.com" + the search domain when a name gives nothing. That name must not leave.
            names.append({"domain_regex": [HOME_LABELS + re.escape(s[1:]) + "$" for s in suffixes], "server": "network"})
            names.append({"domain_suffix": suffixes, "action": "predefined", "rcode": "NXDOMAIN"})
        names.append({"domain_suffix": HOME_REVERSE, "server": "network"})
    address = {"query_type": ["A", "AAAA"]}
    fake = {"server": "fake"} if ttl is None else {"server": "fake", "rewrite_ttl": ttl}
    if not get("no_onion_rule"):
        names.append({**onion, **address, **fake})
        names.append({**onion, "action": "predefined", "rcode": "NXDOMAIN"})
    if not get("no_https_rule"):
        names.append({"query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR"})
    if country in ("dns", "dns4"):
        # The country is decided when the name is asked: listed countries and ranges get their real address, all others a fake one.
        lists = use("lab-yy", "lab-both", "lab-xx", *get("real_countries", []))
        if not get("no_names_first"):
            # A site that is decided by its name must keep its fake address, else the name is lost for the rules above.
            names.append({**address, "domain_suffix": ["siteb.example", "both.example", "sited.example"], **fake})
            names.append({**address, "rule_set": use("lab-ads", "lab-catd"), **fake})
        if country == "dns4":
            # Only the IPv4 address decides, so that one name cannot go two ways.
            names.append({"query_type": ["AAAA"], "action": "predefined", "rcode": "NOERROR"})
            asked = {"query_type": ["A"]}
        else:
            asked = address
        gate = {"clash_mode": "ready"} if get("gate") else {}
        names.append({**asked, **gate, "action": "evaluate", "server": "tor-dns", "timeout": get("evaluate_timeout", "3s")})
        names.append({**asked, "match_response": True, "rule_set": lists, "action": "respond"})
        names.append({**asked, "match_response": True, "ip_cidr": ["45.10.20.0/24", "45.10.30.0/24", "2001:db8:10::/47"], "action": "respond"})
        if get("nx_respond"):
            names.append({**asked, "match_response": True, "response_rcode": "NXDOMAIN", "action": "respond"})
        if country == "dns" and not get("no_empty_rule"):
            names.append({**asked, "match_response": True, "ip_accept_any": True, "invert": True, "action": "respond"})
    names.append({**address, **fake})

    outbounds = [
        {"type": "direct", "tag": "direct", "domain_resolver": {"server": "network", "strategy": get("strategy")} if get("strategy") else "network"},
        {"type": "socks", "tag": "tor", "server": "127.0.0.1", "server_port": get("socks", 19050), "version": "5"},
        {"type": "socks", "tag": "tor-names", "server": "127.0.0.1", "server_port": get("socks", 19050), "version": "5", "username": "names", "password": "x"},
    ]
    for login in tor_apps.values():
        outbounds.append({"type": "socks", "tag": "tor-" + login, "server": "127.0.0.1", "server_port": get("socks", 19050), "version": "5", "username": login, "password": "x"})

    fake_server = {"type": "fakeip", "tag": "fake", "inet4_range": get("range4") or fake4(get("epoch", 0))}
    if ipv6:
        fake_server["inet6_range"] = fake6(get("epoch", 0))
    network = {"type": get("network_dns", "local"), "tag": "network"}
    if network["type"] == "udp":
        network["server"] = get("network_server", "192.168.77.1")  # as 3.x: read once, before the start
    route = {"auto_detect_interface": True, **({"default_mark": get("mark")} if get("mark") else {}), "default_domain_resolver": "network", "find_process": True, "rules": rules, "final": "tor" if whole else "direct"}
    if sets:
        route["rule_set"] = list(sets.values())
    return {
        "log": {"level": get("log", "debug"), "timestamp": True},
        "dns": {
            "servers": [fake_server, network, {"type": "tcp", "tag": "tor-dns", "server": get("tor_dns", "9.9.9.9"), "server_port": 53, "detour": "tor-names"}],
            "rules": names,
            "final": "tor-dns",
        },
        "inbounds": [{
            "type": "tun", "tag": "tun-in", "interface_name": "OnionHop",
            "address": [TUN4, TUN6] if ipv6 or get("tun6") else [TUN4],
            "auto_route": True, **({"auto_redirect": True} if get("auto_redirect") else {}), "strict_route": get("strict", True), "stack": get("stack", "gvisor"),
        }],
        "outbounds": outbounds,
        "route": route,
        **({"experimental": {"clash_api": {"external_controller": "127.0.0.1:19090", "secret": "lab", "default_mode": "waiting"}}} if get("gate") else {}),
    }


if __name__ == "__main__":
    import json
    for mode in ("none", "resolve", "resolve_sniff", "dns", "dns4"):
        json.dumps(build({"country": mode}))
    print("ok")
