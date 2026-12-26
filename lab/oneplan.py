"""ONE plan and ONE order of the rules for Windows and Linux: the later RoutingPlan as a sing-box 1.14.9 configuration.

Put together after E1 and E2 had run on both systems. Every difference between the systems stands at a line marked
"Windows:" or "Linux:". Keys of the plan that start with "test_" exist only for counter tests.
The same file ran in the lab of Windows and in the lab of Linux (only comments were changed afterwards)."""
import re

TUN4, TUN6 = "198.19.255.1/30", "fdfe:dcba:9876::1/126"           # the tunnel's own addresses, 198.19.255.2 is its DNS server
OWN = ["198.19.255.0/30", "fdfe:dcba:9876::/126"]
OLD = ["198.18.0.0/15", "fd6f:6e69:6f6e::/48"]                    # every range that OnionHop ever gives out
HOME_SUFFIXES = ["local", "lan", "home.arpa"]
# At most one ordinary label in front of a home suffix, and any number of service labels such as _ipp._tcp.
HOME_LABELS = r"^(_[^.]+\.)*([^_.][^.]*\.)?(_[^.]+\.)*"
HOME_REVERSE = [".10.in-addr.arpa", ".168.192.in-addr.arpa", ".254.169.in-addr.arpa"] + [f".{n}.172.in-addr.arpa" for n in range(16, 32)] \
    + [".c.f.ip6.arpa", ".d.f.ip6.arpa", ".8.e.f.ip6.arpa"]
REFUSE = {"action": "reject", "no_drop": True}      # always with no_drop, else sing-box goes silent after 50 refusals
EPOCHS = 7


def fake4(epoch):
    """Seven ranges of 16,384 addresses. The eighth part of 198.18.0.0/15 holds the tunnel's own address."""
    return f"198.{18 + (epoch >> 2 & 1)}.{(epoch & 3) * 64}.0/18"


def fake6(epoch):
    return f"fd6f:6e69:6f6e:{epoch:x}::/64"


def build(plan):
    get = plan.get
    windows = plan["system"] == "windows"
    whole = plan["default"] == "tor"
    ipv6 = get("ipv6", True)
    sites = get("sites", [])
    apps = plan["apps"]
    check = get("check")
    epoch = get("epoch", 0)
    assert 0 <= epoch < EPOCHS
    fake = {"action": "route", "server": "fake", "rewrite_ttl": 5}
    # Windows: after "does not exist" it asks the servers of the other adapters too, which costs 12 seconds. So: empty.
    # Linux: "does not exist" stays, the C library needs it.
    nothing = {"action": "predefined", "rcode": "NOERROR" if windows else "NXDOMAIN"}
    empty = {"action": "predefined", "rcode": "NOERROR"}

    def outbound(login):
        return "tor-" + login if login else "tor"

    def match(app):
        """Windows: "paths" holds the long path and the short 8.3 path, because a program can be started by both."""
        return {"process_path": app["paths"]} if "paths" in app else {"process_path_regex": [app["regex"]]}

    def tag(site):
        return site.get("tag") or ("geosite-" if site["kind"] == "category" else "geoip-") + site["value"]

    def site_rules(kinds):
        """Blocked before direct."""
        out = []
        for path in ("blocked", "direct"):
            chosen = [s for s in sites if s["kind"] in kinds and s["path"] == path]
            domains = [s["value"] for s in chosen if s["kind"] == "domain"]
            ranges = [s["value"] for s in chosen if s["kind"] == "range"]
            lists = [tag(s) for s in chosen if s["kind"] in ("category", "country")]
            action = REFUSE if path == "blocked" else {"action": "route", "outbound": "direct"}
            out += [{"domain_suffix": domains, **action}] if domains else []
            out += [{"ip_cidr": ranges, **action}] if ranges else []
            out += [{"rule_set": lists, **action}] if lists else []
        return out

    blocked = [match(a) for a in apps if a["path"] == "blocked"]
    direct = [match(a) for a in apps if a["path"] == "direct"]
    through = [(match(a), a.get("login")) for a in apps if a["path"] == "tor"]
    onion = {"domain_suffix": [".onion"]}
    by_name = [s for s in sites if s["kind"] in ("domain", "category")]
    by_address = [s for s in sites if s["kind"] in ("country", "range")]
    own_dns = {"ip_cidr": OWN, "port": [53], "action": "hijack-dns"}
    all_dns = {"port": [53], "action": "hijack-dns"}

    # --- connections ---------------------------------------------------------------------------------------------
    # 1. questions to the tunnel's own DNS server. Only a safety net: sing-box 1.14.9 takes them before it reads the rules
    #    ("test_dns": "late" ran without this rule on both systems, and names worked)
    rules = {"front": [all_dns], "late": []}.get(get("test_dns"), [own_dns])
    # 2. made-up addresses of an earlier start that a program still keeps
    rules.append({"ip_cidr": OLD, **REFUSE})
    # 3. the request by which OnionHop sees that the tunnel carries
    if check:
        rules.append({"domain": [check["name"]], "port": [check["port"]], "network": ["tcp"], "action": "route", "outbound": "tor-check"})
    # 4. Tor, bridge programs, OnionHop itself: only TCP, on every port
    rules.append({"process_path": plan["engine"], "network": ["tcp"], "action": "route", "outbound": "direct"})
    # 5. only with Snowflake: UDP from port 1024 on
    if get("engine_udp"):
        rules.append({"process_path": plan["engine"], "network": ["udp"], "port_range": ["1024:"], "action": "route", "outbound": "direct"})
    if get("lab_direct"):
        rules.append({"process_path": plan["lab_direct"], "action": "route", "outbound": "direct"})     # programs of the test machine
    # 6. all other questions, to whatever server. Behind number 4, or Tor could not reach a relay or bridge on port 53
    rules.append(all_dns)
    # 7. blocked programs, before the home network
    rules += [{**m, **REFUSE} for m in blocked]
    # 8. home network
    rules.append({"ip_is_private": True, **({"action": "route", "outbound": "direct"} if get("local", True) else REFUSE)})
    # 9. .onion
    rules.append({**onion, "network": ["udp"], **REFUSE})
    rules += [{**m, **onion, "action": "route", "outbound": outbound(login)} for m, login in through]
    rules.append({**onion, "action": "route", "outbound": "tor"})
    # 10. by name and category. A program with its own encrypted name lookup comes with a bare address. Only then the name
    #     is read from the first packet
    if by_name:
        rules.append({"ip_cidr": ["0.0.0.0/0", "::/0"], "network": ["tcp"], "port": [80, 443], "action": "sniff", "sniffer": ["tls", "http"], "timeout": "300ms"})
    rules += site_rules(("domain", "category"))
    # 11. by country and range. No 'resolve': the address was looked up when the name was asked
    rules += site_rules(("country", "range"))
    # 12. direct programs
    rules += [{**m, "action": "route", "outbound": "direct"} for m in direct]
    # 13. per Tor program: UDP and ping refused, then its own login
    for m, login in through:
        rules.append({**m, "network": ["udp", "icmp"], **REFUSE})
        rules.append({**m, "action": "route", "outbound": outbound(login)})
    # 14. everything else
    if whole:
        rules.append({"network": ["udp", "icmp"], **REFUSE})
    elif not get("test_unknown_open"):
        # A program that closes its socket right after sending is not found any more. It could be a Tor program, and the
        # default way is direct here. "invert" turns a whole rule around, so this needs a rule made of two.
        rules.append({"type": "logical", "mode": "and", "rules": [{"network": ["udp"]}, {"process_path_regex": ["."], "invert": True}], **REFUSE})

    # --- names ---------------------------------------------------------------------------------------------------
    def ask(which, server):
        if not windows:
            return [{**which, "action": "route", "server": server}]
        return [{**which, "action": "evaluate", "server": server},
                {**which, "match_response": True, "response_rcode": "NXDOMAIN", **empty},
                {**which, "action": "respond"}]

    address = {"query_type": ["A", "AAAA"]}
    suffixes = HOME_SUFFIXES + list(get("search", []))
    names = [{"domain": [check["name"]], **address, **fake}] if check else []
    # By name only, never by program: the system asks for all programs, and an owner can be guessed wrong
    names += ask({"domain": plan["engine_names"]}, "network") if get("engine_names") else []
    names += [{**m, **REFUSE} for m in blocked]
    names += ask({"domain_regex": [r"^[^.]+$"] + [HOME_LABELS + re.escape(s) + "$" for s in suffixes]}, "network")
    names.append({"domain_suffix": ["." + s for s in suffixes], **nothing})
    names += ask({"domain_suffix": HOME_REVERSE}, "network")
    names.append({**onion, **address, **fake})
    names.append({**onion, **nothing})
    names.append({"query_type": ["HTTPS", "SVCB"], **empty})
    if by_address:
        # What is decided by its name keeps a made-up address, else the name is lost for the rules above.
        domains = [s["value"] for s in by_name if s["kind"] == "domain"]
        categories = [tag(s) for s in by_name if s["kind"] == "category"]
        names += [{**address, "domain_suffix": domains, **fake}] if domains else []
        names += [{**address, "rule_set": categories, **fake}] if categories else []
        # Only the IPv4 address decides, so that one name cannot go two ways.
        names.append({"query_type": ["AAAA"], **empty})
        a = {"query_type": ["A"]}
        names.append({**a, "clash_mode": "ready", "action": "evaluate", "server": "through-tor", "timeout": "3s"})
        countries = sorted({tag(s) for s in by_address if s["kind"] == "country"})
        ranges = [s["value"] for s in by_address if s["kind"] == "range"]
        names += [{**a, "match_response": True, "rule_set": countries, "action": "respond"}] if countries else []
        names += [{**a, "match_response": True, "ip_cidr": ranges, "action": "respond"}] if ranges else []
    names.append({**address, **fake})
    names += ask({}, "through-tor")

    def tor(tag_, login):
        return {"type": "socks", "tag": tag_, "server": "127.0.0.1", "server_port": plan["socks"], "version": "5", **({"username": login, "password": "x"} if login else {})}

    sets = sorted({tag(s) for s in sites if s["kind"] in ("category", "country")})
    slash = "\\" if windows else "/"
    tun = {"type": "tun", "tag": "tun-in", "interface_name": get("interface", "OnionHop"), "address": [TUN4, TUN6] if ipv6 else [TUN4],
           "auto_route": True, "strict_route": True, "stack": "gvisor"}
    if windows:
        # Windows: quarters, never one default route. It leaves a default route whose gateway looks dead ("dead gateway
        # detection"), and the spare routes of the block are halves.
        tun["route_address"] = ["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2"] + (["::/2", "4000::/2", "8000::/2", "c000::/2"] if ipv6 else []) + list(get("attached", []))
    inbounds = [tun]
    if get("onion_port"):
        # Windows: refuses .onion names itself. A proxy file sends them here.
        inbounds.append({"type": "mixed", "tag": "onion-in", "listen": "127.0.0.1", "listen_port": plan["onion_port"]})
    return {
        "log": {"level": "debug", "timestamp": True, **({"output": plan["log"]} if get("log") else {})},
        "dns": {
            "servers": [
                {"type": "fakeip", "tag": "fake", "inet4_range": fake4(epoch), **({"inet6_range": fake6(epoch)} if ipv6 else {})},
                {"type": "tcp", "tag": "through-tor", "server": plan["dns"], "server_port": 53, "detour": "tor-names"},
                {"type": "local", "tag": "network"},
            ],
            "rules": names,
            "final": "through-tor",
        },
        "inbounds": inbounds,
        "outbounds": [tor("tor", None), tor("tor-names", "names")] + ([tor("tor-check", check["login"])] if check else [])
        + [tor(outbound(login), login) for login in sorted({x for _, x in through if x})] + [{"type": "direct", "tag": "direct"}],
        "route": {
            "auto_detect_interface": True,
            "find_process": True,
            "default_domain_resolver": {"server": "network"},
            **({"default_mark": plan["mark"]} if get("mark") else {}),       # Linux: for the firewall rule of port 53
            "rules": rules,
            "final": "tor" if whole else "direct",
            **({"rule_set": [{"type": "local", "tag": t, "format": "binary", "path": plan["lists"] + slash + t + ".srs"} for t in sets]} if sets else {}),
        },
        # The switch "Tor can answer" (command TorReady). A new port and a new secret at every start.
        **({"experimental": {"clash_api": {"external_controller": f"127.0.0.1:{plan['switch_port']}", "secret": plan["switch_secret"], "default_mode": "waiting"}}} if by_address else {}),
    }
