"""Turns a plan (the later RoutingPlan) into the sing-box 1.14.9 configuration that E1 recommends on Windows.

The order is the one of E1 on Linux. What Windows needs besides stands at the lines marked "Windows:".
configs.py uses this file for the last part of the experiment. Without lists and names of its own it writes nothing."""
import re

OLD4, OLD6 = "198.18.0.0/15", "fd6f:6e69:6f6e::/48"
TUN4, TUN6 = "172.19.0.1/30", "fdfe:dcba:9876::1/126"
HOME_SUFFIXES = ["local", "lan", "home.arpa"]
# At most one ordinary label in front of a home suffix, and any number of service labels such as _ipp._tcp.
HOME_LABELS = r"^(_[^.]+\.)*([^_.][^.]*\.)?(_[^.]+\.)*"
HOME_REVERSE = [".10.in-addr.arpa", ".168.192.in-addr.arpa", ".254.169.in-addr.arpa"] + [f".{n}.172.in-addr.arpa" for n in range(16, 32)] \
    + [".c.f.ip6.arpa", ".d.f.ip6.arpa", ".8.e.f.ip6.arpa"]
REFUSE = {"action": "reject", "no_drop": True}      # always with no_drop, else sing-box goes silent after 50 refusals
EMPTY = {"action": "predefined", "rcode": "NOERROR"}


def fake4(epoch):
    """Seven ranges of 16,384 addresses inside 198.18.0.0/15, which nobody uses on the internet."""
    return f"198.{18 + (epoch >> 2 & 1)}.{(epoch & 3) * 64}.0/18"


def fake6(epoch):
    return f"fd6f:6e69:6f6e:{epoch:x}::/64"


def listed(tags, folder):
    return [{"type": "local", "tag": t, "format": "binary", "path": folder + "\\" + t + ".srs"} for t in tags]


def build(plan):
    get = plan.get
    whole = plan["default"] == "tor"
    ipv6 = get("ipv6", True)
    sites = get("sites", [])
    socks = plan["socks"]
    fake = {"action": "route", "server": "fake", "rewrite_ttl": 5}

    def outbound(login):
        return "tor-" + login if login else "tor"

    def match(app):
        """Windows: a program can be started under its short 8.3 path. The rule has to name both."""
        return {"process_path": app["paths"]} if "paths" in app else {"process_path_regex": [app["regex"]]}

    def tag(site):
        return ("geosite-" if site["kind"] == "category" else "geoip-") + site["value"]

    def site_rules(kinds):
        """Blocked before direct."""
        out = []
        for path in ("blocked", "direct"):
            chosen = [s for s in sites if s["kind"] in kinds and s["path"] == path]
            domains = [s["value"] for s in chosen if s["kind"] == "domain"]
            ranges = [s["value"] for s in chosen if s["kind"] == "range"]
            lists = [tag(s) for s in chosen if s["kind"] in ("category", "country")]
            action = REFUSE if path == "blocked" else {"action": "route", "outbound": "direct"}
            if domains:
                out.append({"domain_suffix": domains, **action})
            if ranges:
                out.append({"ip_cidr": ranges, **action})
            if lists:
                out.append({"rule_set": lists, **action})
        return out

    apps = plan["apps"]
    blocked = [match(a) for a in apps if a["path"] == "blocked"]
    direct = [match(a) for a in apps if a["path"] == "direct"]
    through = [(match(a), a.get("login")) for a in apps if a["path"] == "tor"]
    check = plan["check"]
    onion = {"domain_suffix": [".onion"]}
    by_name = [s for s in sites if s["kind"] in ("domain", "category")]
    by_address = [s for s in sites if s["kind"] in ("country", "range")]

    # --- connections ---------------------------------------------------------------------------------------------
    rules = [
        # 1. addresses of an earlier start that a program still keeps
        {"ip_cidr": [OLD4, OLD6], **REFUSE},
        # 2. the request by which OnionHop sees that the tunnel carries
        {"domain": [check["name"]], "port": [check["port"]], "network": ["tcp"], "action": "route", "outbound": "tor-check"},
        # 3. Tor, bridge programs and OnionHop itself. UDP only for snowflake, and only from port 1024 on
        {"process_path": plan["engine"], "network": ["tcp"], "action": "route", "outbound": "direct"},
    ]
    if get("engine_udp"):
        rules.append({"process_path": plan["engine"], "network": ["udp"], "port_range": ["1024:"], "action": "route", "outbound": "direct"})
    if get("lab_direct"):
        rules.append({"process_path": plan["lab_direct"], "action": "route", "outbound": "direct"})     # programs of the test machine
    # 4. questions into the tunnel's own DNS part
    rules.append({"port": 53, "action": "hijack-dns"})
    # 5. blocked programs, before the home network
    rules += [{**m, **REFUSE} for m in blocked]
    # 6. home network
    rules.append({"ip_is_private": True, **({"action": "route", "outbound": "direct"} if get("local", True) else REFUSE)})
    # 7. .onion
    rules.append({**onion, "network": ["udp"], **REFUSE})
    rules += [{**m, **onion, "action": "route", "outbound": outbound(login)} for m, login in through]
    rules.append({**onion, "action": "route", "outbound": "tor"})
    # 8. by name and category. A program that asks for names in its own encrypted way comes with a bare address. Only then
    #    the name is read from the first packet
    if by_name:
        rules.append({"ip_cidr": ["0.0.0.0/0", "::/0"], "network": ["tcp"], "port": [80, 443], "action": "sniff", "sniffer": ["tls", "http"], "timeout": "300ms"})
    rules += site_rules(("domain", "category"))
    # 9. by country and range. No 'resolve': the address was looked up when the name was asked
    rules += site_rules(("country", "range"))
    # 10. direct programs
    rules += [{**m, "action": "route", "outbound": "direct"} for m in direct]
    # 11. per Tor program: UDP and ping refused, then its own login
    for m, login in through:
        rules.append({**m, "network": ["udp", "icmp"], **REFUSE})
        rules.append({**m, "action": "route", "outbound": outbound(login)})
    # 12. everything else
    if whole:
        rules.append({"network": ["udp", "icmp"], **REFUSE})
    else:
        # A program that closes its socket right after sending is not found any more. It could be a Tor program, and the
        # default way is direct here. "invert" turns a whole rule around, so this needs a rule made of two.
        rules.append({"type": "logical", "mode": "and", "rules": [{"network": ["udp"]}, {"process_path_regex": ["."], "invert": True}], **REFUSE})

    # --- names ---------------------------------------------------------------------------------------------------
    def ask(which, server):
        """Windows: after "does not exist" it asks the DNS servers of the other adapters too, and that costs 12 seconds
        behind strict_route. So that answer becomes an empty one."""
        return [{**which, "action": "evaluate", "server": server},
                {**which, "match_response": True, "response_rcode": "NXDOMAIN", **EMPTY},
                {**which, "action": "respond"}]

    address = {"query_type": ["A", "AAAA"]}
    suffixes = HOME_SUFFIXES + list(get("search", []))
    names = [{"domain": [check["name"]], **address, **fake}]
    names += ask({"process_path": plan["engine"]}, "network")
    if get("engine_names"):
        # Windows: the DNS service asks for all programs, so the rule by program above only catches questions of their own
        names += ask({"domain": plan["engine_names"]}, "network")
    names += [{**m, **REFUSE} for m in blocked]
    names += ask({"domain_regex": [r"^[^.]+$"] + [HOME_LABELS + re.escape(s) + "$" for s in suffixes]}, "network")
    names.append({"domain_suffix": ["." + s for s in suffixes], **EMPTY})
    names += ask({"domain_suffix": HOME_REVERSE}, "network")
    names.append({**onion, **address, **fake})
    names.append({**onion, **EMPTY})
    names.append({"query_type": ["HTTPS", "SVCB"], **EMPTY})
    if by_address:
        # What is decided by its name keeps a made-up address, else the name is lost for the rules above.
        domains = [s["value"] for s in by_name if s["kind"] == "domain"]
        categories = [tag(s) for s in by_name if s["kind"] == "category"]
        if domains:
            names.append({**address, "domain_suffix": domains, **fake})
        if categories:
            names.append({**address, "rule_set": categories, **fake})
        # Only the IPv4 address decides, so that one name cannot go two ways.
        names.append({"query_type": ["AAAA"], **EMPTY})
        a = {"query_type": ["A"]}
        names.append({**a, "clash_mode": "ready", "action": "evaluate", "server": "through-tor", "timeout": "3s"})
        countries = [tag(s) for s in by_address if s["kind"] == "country"]
        ranges = [s["value"] for s in by_address if s["kind"] == "range"]
        if countries:
            names.append({**a, "match_response": True, "rule_set": sorted(set(countries)), "action": "respond"})
        if ranges:
            names.append({**a, "match_response": True, "ip_cidr": ranges, "action": "respond"})
    names.append({**address, **fake})
    names += ask({}, "through-tor")

    def tor(tag_, login):
        return {"type": "socks", "tag": tag_, "server": "127.0.0.1", "server_port": socks, "version": "5", **({"username": login, "password": "x"} if login else {})}

    fake_server = {"type": "fakeip", "tag": "fake", "inet4_range": fake4(get("epoch", 0)), **({"inet6_range": fake6(get("epoch", 0))} if ipv6 else {})}
    sets = sorted({tag(s) for s in sites if s["kind"] in ("category", "country")})
    return {
        "log": {"level": "debug", "timestamp": True, "output": get("log", "@LOG@")},
        "dns": {
            "servers": [
                fake_server,
                {"type": "tcp", "tag": "through-tor", "server": plan["dns"], "server_port": 53, "detour": "tor-names"},
                {"type": "local", "tag": "network"},
            ],
            "rules": names,
            "final": "through-tor",
        },
        "inbounds": [{
            "type": "tun", "tag": "tun-in", "interface_name": get("interface", "@IFACE@"),
            "address": [TUN4, TUN6] if ipv6 else [TUN4],
            "auto_route": True, "strict_route": True, "stack": "gvisor",
            # Windows: two halves, never one default route. Windows leaves a default route whose gateway looks dead for the
            # one of the real adapter ("dead gateway detection"), but it does not leave a more exact route.
            "route_address": ["0.0.0.0/1", "128.0.0.0/1"] + (["::/1", "8000::/1"] if ipv6 else []) + list(get("attached", [])),
        }] + ([{"type": "mixed", "tag": "onion-in", "listen": "127.0.0.1", "listen_port": plan["onion_port"]}] if get("onion_port") else []),
        "outbounds": [tor("tor", None), tor("tor-names", "names"), tor("tor-check", check["login"])]
        + [tor(outbound(login), login) for login in sorted({x for _, x in through if x})] + [{"type": "direct", "tag": "direct"}],
        "route": {
            "auto_detect_interface": True,
            "default_domain_resolver": {"server": "network"},
            "rules": rules,
            "final": "tor" if whole else "direct",
            **({"rule_set": listed(sets, plan["lists"])} if sets else {}),
        },
        # The switch "Tor can answer" (command TorReady). A new port and a new secret at every start.
        **({"experimental": {"clash_api": {"external_controller": f"127.0.0.1:{plan['switch_port']}", "secret": plan["switch_secret"], "default_mode": "waiting"}}} if by_address else {}),
    }
