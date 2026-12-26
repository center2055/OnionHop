"""Experiment E1 on Linux: names and rules inside the tunnel. Runs only on a throwaway machine, see run.sh."""
import json
import os
import re
import signal
import subprocess
import sys
import threading
import time
import traceback

import plan
from world import OUT, World, is_fake, packets

NL = os.environ.get("LAB_REAL_COUNTRY_NET", "")
REAL = os.environ.get("LAB_REAL_COUNTRY", "")
ADS = os.environ.get("LAB_REAL_ADS", "")
RESULTS = {}
T0 = time.time()

TOR = {"way": "tor", "tor": "name", "net": False, "tordns": False, "wire": False}
DIRECT = {"way": "direct", "tor": "", "net": True, "tordns": False}
NONE = {"way": "", "tor": "", "wire": False, "max_ms": 1500}
REFUSED = {"way": "", "err": "ECONNREFUSED", "wire": False, "max_ms": 1000}


def literal(w, title, program, address, port=80, host="{}.web.example", expect=None, counter=False, group="", limit=60, **extra):
    token = w.token()
    got = w.probe(program, "literal", address, port, host.replace("{}", token), limit=limit, **extra)
    got["addrs"] = [address]
    return w.keep(title, program, got, expect or {}, token, counter, group, host)


def planted(w):
    """The capture has to find a question that is tied to the real adapter, else it proves nothing."""
    w.case("Planted leak: a question tied to the real adapter", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"wire": True, "net": True}, counter=True, group="capture")


def rule_kinds(w, udp=True):
    """Every kind of rule of 7a that needs no lookup."""
    w.group = "rules"
    w.case("Tor program, ordinary site", "tor", "http", expect={**TOR, "user": "app1", "addr": "fake"})
    w.case("Program without a rule", "other", "http", expect={**TOR, "user": "", "addr": "fake"})
    w.case("Direct program, ordinary site", "direct", "http", expect={**DIRECT, "addr": "fake", "wire": True})
    w.case("Direct program found by name, other upper and lower case", "named", "http", expect=DIRECT)
    w.case("Blocked program", "blocked", "http", expect={**NONE, "net": False, "tordns": False})
    w.case("Site by name direct, Tor program", "tor", "http", "{}.sited.example", expect=DIRECT)
    w.case("Site by name blocked, Tor program", "tor", "http", "{}.siteb.example", expect={**REFUSED, "tor": "", "net": False})
    w.case("Site by name blocked, direct program", "direct", "http", "{}.siteb.example", expect={**REFUSED, "tor": "", "net": False})
    w.case("Site in both lists: blocked wins", "tor", "http", "{}.both.example", expect={**REFUSED, "tor": "", "net": False})
    w.case("Category blocked, Tor program", "tor", "http", "{}.ads.example", expect={**REFUSED, "tor": "", "net": False})
    w.case("Category direct, Tor program", "tor", "http", "{}.catd.example", expect=DIRECT)
    if REAL:
        w.case("Real list category-ads-all: a name in it is blocked", "tor", "http", "{}." + ADS, expect={**REFUSED, "tor": ""})


def home(w, resolved=False, blocked_late=True):
    w.group = "home"
    to_home = {"way": "home", "tor": "", "net": True, "tordns": False, "addr": "real"}
    for suffix in ("lan", "home.arpa", "corp.internal"):
        w.case(f"Printer name at home, .{suffix}", "tor", "http", "prn{}." + suffix, expect=to_home)
    if not resolved or not blocked_late:
        w.case("Printer name without a dot", "tor", "http", "prn{}", expect=to_home)
    w.case("Printer name .local, printer answers by multicast", "tor", "http", "mprn{}.local", expect={"way": "home", "tor": "", "tordns": False, "addr": "real"})
    if not resolved or not blocked_late:
        w.case("LIMIT: printer name .local that only the router knows is not found", "tor", "http", "prn{}.local", expect={"way": "", "tordns": False, "tor": ""})
    literal(w, "Home address that is not in the attached network", "tor", "10.9.0.5", expect={"way": "homefar", "tor": ""})
    literal(w, "LIMIT: blocked program reaches a device in the attached network", "blocked", "192.168.77.50", expect={"way": "home"})
    if blocked_late:
        literal(w, "LIMIT of the order 'home addresses before blocked programs': blocked program, home address behind the router", "blocked", "10.9.0.5", expect={"way": "homefar"})
    else:
        literal(w, "Blocked program, home address behind the router", "blocked", "10.9.0.5", expect={"way": "", "err": "ECONNREFUSED"})


def onion(w):
    w.group = "onion"
    host = "{}" + "a" * 40 + ".onion"
    w.case(".onion, Tor program", "tor", "http", host, expect={**TOR, "user": "app1", "addr": "fake"})
    w.case(".onion, program without a rule", "other", "http", host, expect={**TOR, "user": "", "addr": "fake"})
    w.case(".onion, direct program", "direct", "http", host, expect={**TOR, "addr": "fake"})
    w.case(".onion, other question (TXT)", "tor", "dns", host, ("TXT",), expect={"rcode": "NXDOMAIN", "net": False, "tordns": False, "wire": False})


def questions(w, blocked_rule=True, aaaa=True):
    w.group = "questions"
    for kind, text in (("TXT", "txt-from-tor"), ("SRV", "srv-from-tor"), ("MX", "mx-from-tor")):
        w.case(f"{kind} question, Tor program", "tor", "dns", args=(kind,), expect={"rcode": "NOERROR", "answers": text, "net": False, "tordns": True, "wire": False})
    w.case("TXT question, direct program", "direct", "dns", args=("TXT",), expect={"rcode": "NOERROR", "answers": "txt-from-tor", "net": False, "wire": False})
    if blocked_rule:
        w.case("TXT question, blocked program", "blocked", "dns", args=("TXT",), expect={"answers": "", "net": False, "tordns": False, "wire": False})
    for kind in ("HTTPS", "SVCB"):
        w.case(f"{kind} question", "tor", "dns", args=(kind,), expect={"rcode": "NOERROR", "answers": "", "net": False, "tordns": False, "wire": False})
    w.case("PTR question for a public address", "tor", "dns", "{}.8.8.8.in-addr.arpa", ("PTR",), expect={"answers": "ptr-from-tor", "net": False, "tordns": True, "wire": False})
    w.case("PTR question for a home address", "tor", "dns", "{}.77.168.192.in-addr.arpa", ("PTR",), expect={"answers": "ptr-from-net", "net": True, "tordns": False})
    w.case("Lifetime of a fake address, A", "tor", "dns", args=("A",), expect={"addr": "fake", "ttl": 5})
    if aaaa:
        w.case("Lifetime of a fake address, AAAA", "tor", "dns", args=("AAAA",), expect={"addr": "fake", "ttl": 5})
    else:
        w.case("AAAA question: empty answer", "tor", "dns", args=("AAAA",), expect={"rcode": "NOERROR", "answers": "", "net": False, "wire": False})


def own_servers(w, guard=False):
    """Programs that do not ask the system but a DNS server of their own choice."""
    w.group = "dns servers"
    hijacked = {"addr": "fake", "net": False, "tordns": False, "wire": False}
    for server, text in (("192.168.77.1", "the router, IPv4"), ("8.8.8.8", "a server on the internet")):
        for how in ("udp", "tcp"):
            w.case(f"Question to {text}, {how}", "tor", "dns", args=("A", server, how), expect=hijacked)
    if w.kernel_ipv6 and w.net_ipv6:
        w.case("Question to the router, IPv6 address of the network", "tor", "dns", args=("A", "fd77::1"), expect=hijacked)
        if guard:
            w.case("Question to the router, link-local IPv6 address: stopped by the firewall rule", "tor", "dns", args=("A", "fe80::1%eth0"), expect={"rcode": "", "net": False, "wire": False})
        else:
            w.case("LIMIT: question to the router, link-local IPv6 address, leaves the computer", "tor", "dns", args=("A", "fe80::1%eth0"), expect={"net": True, "wire": True, "addr": "real"})


def udp(w, fake6=True):
    w.group = "udp"
    w.case("UDP, direct program, fake address", "direct", "udp", args=("{}",), expect={"way": "direct", "addr": "fake", "net": True, "tordns": False}, more={"family": 2})
    w.case("UDP, direct program, socket without connect", "direct", "udp", args=("{}", False), expect={"way": "direct", "addr": "fake"}, more={"family": 2})
    if fake6:
        w.case("UDP, direct program, IPv6 fake address", "direct", "udp", args=("{}",), expect={"way": "direct", "addr": "fake"}, more={"family": 10})
        w.case("UDP, direct program, IPv6 fake address, site has only IPv4", "direct", "udp", "{}.v4only.example", args=("{}",), expect={"way": "direct", "addr": "fake"}, more={"family": 10})
    w.case("UDP, Tor program: refused at once", "tor", "udp", args=("{}",), expect={**REFUSED, "tor": ""})
    w.case("UDP, program without a rule: refused at once", "other", "udp", args=("{}",), expect={**REFUSED, "tor": ""})
    w.case("UDP, Tor program, 80 times in a row: all refused", "tor", "udp", args=("{}", True, 80), more={"limit": 0.5}, expect={"results": ["ECONNREFUSED"], "wire": False})
    address = w.probe("direct", "resolve", w.token() + ".web.example")["addrs"]
    if address:
        w.keep("Ping, direct program, fake address", "direct", w.probe("direct", "ping", address[0]), {})
        w.keep("Ping, Tor program, fake address: refused", "tor", w.probe("tor", "ping", address[0]), {"way": ""})
    w.keep("Ping, direct program, real address", "direct", w.probe("direct", "ping", "192.0.2.10"), {})
    w.keep("Ping, Tor program, real address: refused", "tor", w.probe("tor", "ping", "192.0.2.10"), {"way": ""})


def bridge(w, addr="real"):
    w.group = "bridge"
    w.case("Front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "tor": "", "net": True, "tordns": False, "addr": addr})
    w.case("Bridge program, UDP (Snowflake)", "bridge", "udp", "{}.front.example", args=("{}",), expect={"way": "direct", "net": True, "tordns": False})
    w.case("Bridge program, site that is blocked by name", "bridge", "http", "{}.siteb.example", expect={"way": "direct", "tor": ""})


def ipv6(w, fake6=True):
    w.group = "ipv6"
    literal(w, "IPv6 address, Tor program", "tor", "2001:db8:1::10", expect={"way": "tor", "tor": "ip", "wire": False})
    literal(w, "IPv6 address, direct program", "direct", "2001:db8:1::10", expect={"way": "direct", "tor": ""})
    w.case("Site with IPv6 only, direct program", "direct", "http", "{}.v6only.example", expect=DIRECT)
    if fake6:
        w.case("Site with IPv4 only, direct program uses the IPv6 fake address", "direct", "http", "{}.v4only.example", more={"family": 10}, expect={"way": "direct", "addr": "fake"})


REAL_ADS = {"real_categories": ["geosite-category-ads-all"]} if ADS else {}


def search_list(w, kept, tail=""):
    """A name that gives nothing is asked again with the search domain of the network behind it."""
    w.group = "search domain" + tail
    w.case("Name without an MX entry, Tor program: does 'name.corp.internal' reach the router?", "tor", "search", "nx{}.web.example", args=("MX",),
           expect={"net": not kept, "wire": not kept}, counter=not kept)
    w.case("Name that does not exist, Tor program", "tor", "http", "nx{}.web.example", expect={"net": False, "wire": False})


def world_base(w):
    w.start("base", **REAL_ADS)
    planted(w)
    rule_kinds(w)
    home(w)
    onion(w)
    questions(w)
    own_servers(w)
    udp(w)
    bridge(w)
    ipv6(w)
    search_list(w, True)
    w.case("Service at home, SRV question", "tor", "dns", "_ipp._tcp.prn{}.corp.internal", args=("SRV",), expect={"net": True, "tordns": False})
    w.case("Home name with two labels in front of the suffix: not found any more", "tor", "resolve", "prn{}.office.lan", expect={"err": "NONAME", "net": False, "tordns": False})
    w.group = "old addresses"
    literal(w, "Address of an earlier start, IPv4", "tor", "198.18.64.9", expect={**REFUSED, "tor": ""})
    literal(w, "Address of an earlier start, IPv6", "tor", "fd6f:6e69:6f6e:3::9", expect={**REFUSED, "tor": ""})
    literal(w, "Address of an earlier start, direct program", "direct", "198.18.64.9", expect={**REFUSED, "tor": ""})
    literal(w, "Address of this range that was never given out", "tor", "198.18.60.9", expect={**NONE})
    w.group = "udp"
    slow_network(w, "none")
    w.group = "own encrypted dns"
    literal(w, "Program with a real address and a blocked name in TLS, no 'sniff'", "tor", "192.0.2.10", 443, "{}.ads.example", tls=True, expect={"way": "tor", "tor": "ip"}, counter=True)
    w.stop()
    w.start("sniff-real", sniff_real=True)
    literal(w, "The same with 'sniff' only for real addresses", "tor", "192.0.2.10", 443, "{}.ads.example", tls=True, expect={**NONE})
    literal(w, "Other name in TLS, 'sniff' only for real addresses", "tor", "192.0.2.10", 443, "{}.web.example", tls=True, expect={"way": "tor", "tor": "ip"})
    w.case("Blocked name with a fake address is still refused at once", "tor", "http", "{}.ads.example", expect={**REFUSED, "tor": ""})
    w.stop()
    w.start("blocked-before-home", blocked_before_home=True)
    w.group = "blocked programs before home addresses"
    literal(w, "Blocked program, home address behind the router", "blocked", "10.9.0.5", expect={"way": "", "err": "ECONNREFUSED"})
    literal(w, "Blocked program, printer in the attached network: never enters the tunnel", "blocked", "192.168.77.50", expect={"way": "home"})
    literal(w, "Tor program, home address behind the router", "tor", "10.9.0.5", expect={"way": "homefar"})
    w.stop()
    w.start("no-local", local=False)
    w.group = "home network not allowed"
    literal(w, "Tor program, home address behind the router", "tor", "10.9.0.5", expect={"way": "", "err": "ECONNREFUSED"})
    literal(w, "Tor program, printer in the attached network: never enters the tunnel", "tor", "192.168.77.50", expect={"way": "home"})
    w.case("Direct program: the network's DNS server still works", "direct", "http", expect=DIRECT)
    w.stop()


def world_counter(w):
    """Each rule switched off once. The result has to be the bad one, else the check above cannot fail."""
    w.group = "rule switched off"
    w.start("no-engine-rule", no_engine_rule=True)
    w.case("Without rule 1: front name of a bridge program goes to Tor", "bridge", "http", "{}.front.example", expect={"way": "tor", "tor": "name", "net": False}, counter=True)
    w.stop()
    w.start("no-https-rule", no_https_rule=True)
    w.case("Without the HTTPS rule: a real answer comes back", "tor", "dns", args=("HTTPS",), expect={"answers": "HTTPS", "tordns": True}, counter=True)
    w.stop()
    w.start("no-ttl", ttl=None)
    w.case("Without rewrite_ttl: lifetime of a fake address", "tor", "dns", args=("A",), expect={"addr": "fake", "ttl": 600}, counter=True)
    w.stop()
    w.start("ttl-one", ttl=1)
    w.case("rewrite_ttl 1", "tor", "dns", args=("A",), expect={"addr": "fake", "ttl": 1})
    w.stop()
    w.start("ttl-zero", ttl=0)
    w.case("rewrite_ttl 0", "tor", "dns", args=("A",), expect={"addr": "fake", "ttl": 0})
    w.case("rewrite_ttl 0, whole request", "tor", "http", expect=TOR)
    w.stop()
    w.start("no-no-drop", no_no_drop=True)
    w.case("Without no_drop: 80 refusals in a row, the later ones hang", "tor", "udp", args=("{}", True, 80), more={"limit": 0.3}, expect={"results": ["ECONNREFUSED", "TIMEOUT"]}, counter=True)
    w.case("Without no_drop: the next connection to a blocked site hangs too?", "tor", "http", "{}.ads.example", more={"limit": 3.0}, expect={}, counter=True)
    w.stop()
    w.start("no-home-rule", no_home_rule=True)
    w.case("Without the home rule: printer name goes to Tor", "tor", "http", "prn{}.lan", expect={"way": "tor", "net": False}, counter=True)
    w.stop()
    w.start("home-deep", home_deep=True)
    search_list(w, False, ", every number of labels in front of a home suffix")
    w.group = "rule switched off"
    w.stop()
    w.start("no-udp-rule", no_udp_rule=True)
    before = sum(1 for e in w.events(w.tor_log) if e.get("command") == 3)
    w.probe("tor", "udp", w.token() + ".web.example", "x")
    count = sum(1 for e in w.events(w.tor_log) if e.get("command") == 3) - before
    w.fact("Without the UDP rule: UDP requests arrive at Tor", count > 0, f"{count} requests for UDP at Tor", counter=True)
    w.stop()
    w.start("direct-first", direct_before_blocked=True)
    w.case("Direct before blocked: the site in both lists goes out", "tor", "http", "{}.both.example", expect={"way": "direct", "wire": True}, counter=True)
    w.stop()
    w.start("small-range", range4="198.18.0.0/28")
    first = w.token()
    old = w.probe("tor", "resolve", first + ".web.example")["addrs"]
    old = [a for a in old if ":" not in a][0]
    prefix = w.token()
    for number in range(30):
        w.probe("other", "resolve", f"{prefix}{number}.web.example")
    w.case("Range of 14 fake addresses used up twice: new site", "tor", "http", expect=TOR)
    w.keep("The first site, asked again", "tor", w.probe("tor", "http", first + ".web.example"), TOR, first)
    got = w.probe("tor", "literal", old, 80, "held.example")
    w.fact("The first site, address kept by the program: leads to another site", first not in got.get("said", "") and got.get("way") == "tor", re.sub(prefix, "<other name>", got.get("said", "")), counter=True)
    w.stop()
    w.start("no-old-range-rule", no_old_range_rule=True)
    literal(w, "Without the rule for old ranges: IPv4", "tor", "198.18.64.9", expect={"way": "tor", "tor": "ip"}, counter=True)
    literal(w, "Without the rule for old ranges: IPv6 leaves the computer", "tor", "fd6f:6e69:6f6e:3::9", limit=20, expect={"tor": ""}, counter=True)
    held = sum(1 for dst, _, _, _ in packets(w.pcap) if dst.startswith("fd6f:"))
    w.fact("Packets to an old IPv6 fake address on the real adapter, without the rule", held > 0, f"{held} packets", counter=True)
    w.stop()
    w.group = "auto_redirect"
    if w.start("auto-redirect", auto_redirect=True) is not None:
        own_servers_group = w.group
        w.case("auto_redirect: Tor program", "tor", "http", expect={**TOR, "user": "app1"}, group="auto_redirect")
        w.case("auto_redirect: direct program", "direct", "http", expect=DIRECT, group="auto_redirect")
        w.case("auto_redirect: blocked program", "blocked", "http", expect={**NONE}, group="auto_redirect")
        w.case("LIMIT of auto_redirect: question to the router, link-local IPv6 address, still leaves the computer", "tor", "dns", args=("A", "fe80::1%eth0"), expect={"rcode": "", "net": False, "wire": True}, group="auto_redirect")
        w.case("LIMIT of auto_redirect: question tied to the real adapter still leaves the computer", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"net": False, "wire": True}, group="auto_redirect")
        w.case("auto_redirect: front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True, "tordns": False}, group="auto_redirect")
        w.case("auto_redirect: UDP of a Tor program", "tor", "udp", args=("{}",), expect={**REFUSED}, group="auto_redirect")
    w.stop()


def country_cases(w, mode):
    """The same questions for every way to build country and range rules."""
    w.group = f"country: {mode}"
    counter = mode == "forgotten"
    via = {"tor": ""}
    by_name = mode == "dns4"
    w.case("Direct country, Tor program", "tor", "http", "{}.cc.example", expect={"way": "tor", "tor": "name"} if counter else {"way": "direct", **via}, counter=counter)
    w.case("Blocked country, Tor program", "tor", "http", "{}.cblk.example", expect={"way": "tor", "tor": "name"} if counter else {**NONE}, counter=counter)
    w.case("Direct range, Tor program", "tor", "http", "{}.rng.example", expect={"way": "tor"} if counter else {"way": "direct", **via}, counter=counter)
    w.case("Blocked range, direct program", "direct", "http", "{}.rblk.example", expect={"way": "direct"} if counter else {**NONE, "wire": False} | ({"wire": True} if not by_name else {}), counter=counter)
    if counter:
        return
    w.case("Country in both lists: blocked wins", "tor", "http", "{}.ccboth.example", expect={**NONE})
    w.case("Blocked country, direct program", "direct", "http", "{}.cblk.example", expect={"way": "", "tor": ""})
    w.case("Direct country, direct program", "direct", "http", "{}.cc.example", expect={"way": "direct", "tor": ""})
    if REAL:
        w.case(f"Real list geoip-{REAL}, Tor program", "tor", "http", "{}.real.example", expect={"way": "direct", **via})
    w.case("Other country, Tor program: does Tor still get the name?", "tor", "http", expect={"way": "tor", "tor": "name" if by_name else "ip", "net": False, "wire": False, "tordns": True, "user": "app1"})
    w.case("Other country, direct program", "direct", "http", expect={"way": "direct", "tor": "", "tordns": by_name})
    w.case("Site with IPv4 only in the direct country, Tor program", "tor", "http", "{}.cc4.example", expect={"way": "direct", **via})
    w.case("IPv4 in the direct country, IPv6 elsewhere, Tor program", "tor", "http", "{}.mixed.example", expect={"way": "direct", **via})
    w.case("IPv4 in the blocked country, IPv6 elsewhere, Tor program", "tor", "http", "{}.mixblk.example", expect={"way": ""})
    w.case("Site with IPv6 only, Tor program", "tor", "http", "{}.v6only.example", expect={"way": "tor"})
    w.case("Site with IPv6 only, direct program", "direct", "http", "{}.v6only.example", expect={"way": "direct"})
    w.case("Name blocked, address in the direct country", "tor", "http", "{}.adscc.example", expect={**REFUSED, "tor": "", "net": False, "tordns": False})
    w.case("Name that does not exist, Tor program", "tor", "http", "nx{}.web.example", expect={"net": False, "wire": False})
    onion(w)
    w.group = f"country: {mode}"
    w.case("UDP, direct program, ordinary site", "direct", "udp", args=("{}",), expect={"way": "direct"})
    w.case("UDP, direct program, blocked country", "direct", "udp", "{}.cblk.example", args=("{}",), expect={"way": "direct" if mode == "resolve_sniff" else ""})
    w.case("UDP, Tor program, direct country", "tor", "udp", "{}.cc.example", args=("{}",), expect={})
    w.case("Server that speaks first (mail, SSH), Tor program", "tor", "http", args=(7000,), expect={"way": "tor"})
    w.case("Front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True, "tordns": w.resolver == "resolved" or w.asks_first})


def stall(w, mode):
    """Does one slow lookup hold up everything else?"""
    w.group = f"country: {mode}"
    calm = w.probe("direct", "literal", "192.0.2.10", 80, "calm.example")
    slow = w.later("tor", "http", w.token() + ".slow.example", more={"limit": 15.0})
    time.sleep(1.0)
    other = w.probe("direct", "literal", "192.0.2.10", 80, "meanwhile.example")
    name = w.probe("other", "dns", w.token() + ".web.example", "TXT")
    result = slow()
    waits = (other.get("ms") or 9999) >= 500
    bad = mode == "resolve"
    w.fact("A lookup of 4 seconds through Tor: does another program have to wait?" + (" Yes, the whole tunnel stands still" if bad else ""), waits == bad,
           f"another connection {other.get('ms')} ms (calm: {calm.get('ms')} ms), a DNS question {name.get('ms')} ms, the slow site itself {result.get('ms')} ms, way '{result.get('way')}{result.get('err')}'", counter=bad)


def slow_network(w, mode, bad=False):
    """A direct program sends UDP to a name for which the network's DNS server needs 4 seconds."""
    calm = w.probe("direct", "literal", "192.0.2.10", 80, "calm.example")
    slow = w.later("direct", "udp", w.token() + ".slownet.example", "x", more={"limit": 9.0})
    time.sleep(1.0)
    other = w.probe("direct", "literal", "192.0.2.10", 80, "meanwhile.example")
    result = slow()
    waits = (other.get("ms") or 9999) >= 500
    w.fact("UDP of a direct program, the network's DNS server needs 4 seconds: does another program have to wait?" + (" Yes, the whole tunnel stands still" if bad else ""), waits == bad,
           f"another connection {other.get('ms')} ms (calm: {calm.get('ms')} ms), the slow UDP answer after {result.get('ms')} ms, way '{result.get('way')}{result.get('err')}'", counter=bad)


def tor_hangs(w, mode):
    """Tor runs but is still connecting: it takes requests and answers none. As in every start with 'block first'."""
    open(w.tor_log + ".hang", "w").close()
    time.sleep(0.3)
    w.group = f"country: {mode}"
    w.case("Tor still connecting: direct program, new site", "direct", "http", more={"limit": 12.0}, expect={"way": "direct", "max_ms": 4000})
    w.case("Tor still connecting: direct program, the next site", "direct", "http", more={"limit": 12.0}, expect={"way": "direct", "max_ms": 4000})
    w.case("Tor still connecting: front name of a bridge program", "bridge", "http", "{}.front.example", more={"limit": 12.0}, expect={"way": "direct", "max_ms": 1000})
    w.case("Tor still connecting: printer at home", "tor", "http", "prn{}.lan", expect={"way": "home", "max_ms": 1000})
    w.case("Tor still connecting: name in a blocked category", "tor", "http", "{}.ads.example", expect={"way": "", "err": "ECONNREFUSED", "max_ms": 1000})
    os.remove(w.tor_log + ".hang")
    time.sleep(0.6)
    w.case("Tor ready again: Tor program", "tor", "http", expect={"way": "tor", "net": False, "wire": False})


def no_tor(w, mode):
    """Tor is not ready yet: what do direct programs notice?"""
    w.group = f"country: {mode}"
    w.faketor.terminate()
    w.faketor.wait()
    time.sleep(0.3)
    w.case("Tor not ready: direct program, new site", "direct", "http", expect={"way": "direct", "max_ms": 1500})
    w.case("Tor not ready: Tor program", "tor", "http", expect={"way": "", "wire": False, "max_ms": 7000})
    w.case("Tor not ready: TXT question", "direct", "dns", args=("TXT",), expect={"answers": "", "max_ms": 6500})
    w.start_tor()
    time.sleep(0.6)


def world_country(w):
    real = {"real_countries": ["geoip-" + REAL], "real_categories": ["geosite-category-ads-all"]} if REAL else {}
    for mode in ("forgotten", "resolve", "resolve_sniff", "dns4"):
        started = w.start("country-" + mode, country=mode, **real)
        if started is None:
            w.fact("sing-box starts", False, "; ".join(w.box_errors()[-2:]), group=f"country: {mode}")
            continue
        country_cases(w, mode)
        if mode != "forgotten":
            stall(w, mode)
            slow_network(w, mode, mode == "resolve")
            no_tor(w, mode)
            tor_hangs(w, mode)
        w.stop()
    w.start("country-resolve_sniff-udp", country="resolve_sniff", udp_resolve=True)
    w.group = "country: resolve_sniff, 'resolve' for UDP too"
    slow_network(w, "resolve_sniff", True)
    w.case("UDP, direct program, blocked country", "direct", "udp", "{}.cblk.example", args=("{}",), expect={"way": ""})
    w.stop()
    w.start("country-dns-both", country="dns")
    w.group = "country: IPv4 and IPv6 decide each for itself"
    w.case("IPv4 in the direct country, IPv6 elsewhere: goes the other way", "tor", "http", "{}.mixed.example", expect={"way": "tor"}, counter=True)
    w.case("IPv4 in the blocked country, IPv6 elsewhere: is not blocked", "tor", "http", "{}.mixblk.example", expect={"way": "tor"}, counter=True)
    w.faketor.terminate()
    w.faketor.wait()
    time.sleep(0.3)
    w.case("Tor not ready, with an inverted rule for empty answers: direct programs find no names", "direct", "http", expect={"way": ""}, counter=True)
    w.start_tor()
    time.sleep(0.6)
    w.stop()
    w.start("country-dns4-nx", country="dns4", nx_respond=True, home_deep=True)
    w.group = "country: dns4"
    w.case("With the real answer 'does not exist' and the old home rule: the name reaches the router", "tor", "http", "nx{}.web.example", expect={"net": True, "wire": True}, counter=True)
    w.stop()
    w.start("country-dns4-nx-kept", country="dns4", nx_respond=True)
    w.case("With the real answer 'does not exist' and the new home rule", "tor", "http", "nx{}.web.example", expect={"net": False, "wire": False, "err": "NAME:NONAME"})
    w.stop()
    w.start("country-dns4-gate", country="dns4", gate=True)
    w.group = "country: dns4, asked only when Tor is ready"
    open(w.tor_log + ".hang", "w").close()
    time.sleep(0.3)
    w.case("Tor still connecting: direct program, new site", "direct", "http", expect={"way": "direct", "max_ms": 500})
    w.case("Tor still connecting: direct country, Tor program: not known yet, waits for Tor", "tor", "http", "{}.cc.example", more={"limit": 1.0}, expect={"way": "", "net": False, "wire": False})
    os.remove(w.tor_log + ".hang")
    time.sleep(0.5)
    begin = time.time()
    done = switch(w, "ready")
    w.fact("The switch is told to the running sing-box", done, f"after {round((time.time() - begin) * 1000)} ms")
    w.case("After the switch: direct country, Tor program", "tor", "http", "{}.cc.example", expect={"way": "direct", "tor": ""})
    w.case("After the switch: blocked country, Tor program", "tor", "http", "{}.cblk.example", expect={"way": "", "err": "ECONNREFUSED"})
    w.case("After the switch: other country, Tor program", "tor", "http", expect={"way": "tor", "tor": "name", "net": False, "wire": False})
    said = w.inner("curl -s -m 3 -o /dev/null -w '%{http_code}' -X PATCH -d '{\"mode\":\"waiting\"}' http://127.0.0.1:19090/configs", False)
    w.fact("The switch without the secret is refused", said.strip().startswith("401"), f"HTTP {said.strip()}", counter=True)
    w.stop()
    w.start("country-one-resolve", country="resolve", resolve_for_all=True)
    w.case("One 'resolve' for all programs: names of a direct program reach the server behind Tor", "direct", "http", expect={"way": "direct", "tordns": True}, counter=True, group="country: resolve")
    w.stop()
    w.start("country-no-onion-rule", country="resolve", no_onion_rule=True)
    w.case("Without the .onion rules before 'resolve': .onion is asked at a DNS server", "tor", "http", "{}" + "a" * 40 + ".onion", expect={"way": "", "tordns": True}, counter=True, group="country: resolve")
    w.stop()
    w.start("country-dns4-names-late", country="dns4", no_names_first=True)
    w.case("Without 'names first': the blocked name in the direct country goes out", "tor", "http", "{}.adscc.example", expect={"way": "direct"}, counter=True, group="country: dns4")
    w.stop()


def world_stop(w):
    w.group = "after stop"
    w.start("epoch0", epoch=0)
    held = {}
    for program in ("tor", "direct"):
        token = w.token()
        name = token + ".web.example"
        got = w.probe(program, "http", name)
        held[program] = (name, got["addrs"][0], got["addrs"][-1])
        w.keep("Before the stop", program, got, {"addr": "fake"}, token)
    seconds = w.stop()
    w.fact("sing-box ends", seconds < 3, f"after {seconds} s")
    for program in ("tor", "direct"):
        got = w.probe(program, "http", held[program][0])
        w.keep(f"Right after the stop ({round(time.time() - w.stopped, 1)} s): the same name again", program, got, {"addr": "real", "way": "direct"})
    left = w.inner("ip rule show; ip -6 rule show; ip link show OnionHop 2>&1", False)
    w.fact("Rules and adapter are gone after a normal stop", "2022" not in left and "does not exist" in left, f"{left.count('2022')} rules left")
    before = sum(1 for dst, _, _, _ in packets(w.pcap) if is_fake(dst))
    got = w.probe("tor", "literal", held["tor"][1], 80, "held.example", limit=20)
    time.sleep(0.3)
    sent = sum(1 for dst, _, _, _ in packets(w.pcap) if is_fake(dst)) - before
    w.fact("A program that kept the fake address: what it sees", True, f"'{got.get('way')}{got.get('err')}' after {got.get('ms')} ms, {sent} packets to the fake address on the real adapter (no name in them)")
    time.sleep(max(0, 10 - (time.time() - w.stopped)))
    for program in ("tor", "direct", "blocked", "other"):
        w.case("10 seconds after the stop: new site", program, "http", expect={"way": "direct", "addr": "real", "net": True})
    w.group = "next start"
    w.start("epoch1", epoch=1)
    got = w.probe("tor", "literal", held["tor"][1], 80, "held.example")
    w.keep("Next start with another range: the kept address is refused at once", "tor", got, {"way": "", "err": "ECONNREFUSED", "max_ms": 1000})
    w.case("Next start with another range: new request", "tor", "http", expect=TOR)
    w.stop()
    w.start("epoch0-again", epoch=0)
    # The first names after the start take the first addresses, so a kept address now belongs to another site.
    token = w.token()
    for number in range(4):
        w.probe("other", "resolve", f"{token}{number}.web.example")
    got = w.probe("tor", "literal", held["tor"][1], 80, "held.example")
    wrong = token in got.get("said", "")
    w.fact("Next start with the same range: the kept address leads to another site", wrong, re.sub(token, "<other name>", got.get("said", "") or got.get("err", "")), counter=True)
    w.stop()

    w.group = "after kill -9"
    w.start("killed", epoch=2)
    w.stop(signal.SIGKILL)
    time.sleep(0.3)
    left = w.inner("ip rule show; ip -6 rule show", False)
    w.fact("What kill -9 leaves behind", True, f"{len(re.findall(r'^9\d\d\d:', left, re.M))} routing rules, adapter {'there' if 'OnionHop' in w.inner('ip -o link', False) else 'gone'}")
    w.case("After kill -9: direct program", "direct", "http", expect={"way": "direct", "addr": "real"})
    literal(w, "After kill -9: IPv6 address", "direct", "2001:db8:1::10", expect={"way": "direct"})
    started = w.start("killed-again", epoch=3)
    w.fact("Start again over the leftovers", started is not None, f"after {started} s" if started else "; ".join(w.box_errors()[-1:]))
    w.case("Start again over the leftovers: Tor program", "tor", "http", expect=TOR)
    w.stop()
    left = w.inner("ip rule show; ip -6 rule show", False)
    w.fact("A normal stop also removes the leftovers", not re.findall(r"^9\d\d\d:", left, re.M), f"{len(re.findall(r'^9\d\d\d:', left, re.M))} routing rules left")
    w.start("killed-v4", ipv6=False)
    w.stop(signal.SIGKILL)
    time.sleep(0.3)
    literal(w, "After kill -9 of a tunnel without IPv6: IPv6 stays dead until the rules are removed", "direct", "2001:db8:1::10", expect={"way": "", "err": ["ENETUNREACH", "EHOSTUNREACH", "EACCES"]})
    w.inner("for f in -4 -6; do ip $f rule show | sed -n \"s/^\\(90[0-9][0-9]\\):.*/\\1/p\" | while read p; do ip $f rule del pref $p; done; done", False)
    literal(w, "After removing the rules by hand (the later 'Repair')", "direct", "2001:db8:1::10", expect={"way": "direct"})


def race(w, tag, **options):
    """A Tor program that asks for a new name every few milliseconds while the tunnel starts."""
    prefix = w.token("r")
    asking = w.later("tor", "stream", prefix, ".web.example", 5.0, 0.005)
    time.sleep(1.2)
    w.start(tag, wait=0, **options)
    begin, ready = w.box_begin, w.box_ready
    result = asking()["asked"]
    numbers = [(at, address) for at, _, address, _ in result if ":" in address or address[:1].isdigit()]
    real = [at for at, address in numbers if not is_fake(address)]
    fake = [at for at, address in numbers if is_fake(address)]
    failed = [at for at, _, address, _ in result if not (":" in address or address[:1].isdigit())]
    late = [at for at in real if at > ready]
    w.fact("Names of a Tor program while the tunnel starts", bool(fake) and bool(real) and real[-1] - ready < 1,
           f"{len(result)} names; 'started' {round(ready - begin, 2)} s after the start; last name past the tunnel {round((real[-1] if real else begin) - ready, 2)} s relative to 'started'; "
           f"first name inside {round((fake[0] if fake else 0) - ready, 2)} s; {len(late)} names went out after 'started'; {len(failed)} failed")


def world_change(w):
    """Another network while the tunnel is up, plain resolv.conf."""
    w.group = "change: resolv.conf"
    race(w, "change")
    asked = w.token("c")
    w.keep("Before", "direct", w.probe("direct", "until", asked, ".v4only.example", "dst=192.0.2.10", 10), {"within_ms": 3000})
    w.resolv_conf("192.168.77.2", "in place")
    w.keep("Other DNS server, file written in place", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.12", 25), {"within_ms": 10000})
    w.resolv_conf("192.168.77.1", "rename")
    w.keep("Other DNS server, file replaced", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.10", 25), {"within_ms": 10000})
    to_other = "ip addr flush dev eth0 scope global; ip addr add 192.168.88.10/24 dev eth0; ip route replace default via 192.168.88.1"
    to_first = "ip addr flush dev eth0 scope global; ip addr add 192.168.77.10/24 dev eth0; ip route replace default via 192.168.77.1"
    w.inner(to_other)
    w.resolv_conf("192.168.88.1")
    w.keep("Other network, new address and DNS server at once", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 30), {"within_ms": 10000})
    w.case("Other network: Tor program", "tor", "http", expect=TOR)
    w.case("Other network: printer name at home", "tor", "dns", "prn{}.lan", args=("A",), expect={"addr": "real", "net": True, "tordns": False})
    w.case("Other network: front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True, "tordns": False})
    w.resolv_conf("192.168.88.1", search="office.example")
    time.sleep(5.5)
    w.case("Other search domain than at the start: printer name without a dot is asked through Tor", "tor", "http", "prn{}", expect={"way": "tor", "net": False}, counter=True)
    w.inner("ip link set eth0 down; sleep 3; ip link set eth0 up; " + to_first)
    w.resolv_conf("192.168.77.1")
    w.keep("Adapter off for 3 seconds, then the first network", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.10", 30), {"within_ms": 10000})
    w.inner(to_other)
    time.sleep(6)
    w.resolv_conf("192.168.88.1")
    w.keep("New address first, DNS server 6 seconds later", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 30), {"within_ms": 10000})
    w.stop()
    w.inner(to_first)
    w.resolv_conf("192.168.77.1")
    w.start("change-fixed", network_dns="udp")
    w.case("DNS server read once before the start (as 3.x): works at first", "direct", "http", expect={"way": "direct"}, counter=True)
    w.inner(to_other)
    w.resolv_conf("192.168.88.1")
    w.inner("true")
    # The lab's first DNS server would still be reachable over the router, as no real one is.
    w.ns("home", "ip addr del 192.168.77.1/24 dev lan0; ip addr add 192.168.77.1/32 dev lo; iptables -I INPUT -d 192.168.77.1 -s 192.168.88.0/24 -j DROP", False)
    w.keep("DNS server read once before the start (as 3.x): after the change no names", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 12), {"way": ""}, counter=True)
    w.stop()


def world_resolved(w):
    """The same with systemd-resolved, which asks for all programs."""
    w.group = "systemd-resolved"
    race(w, "resolved", **REAL_ADS)
    time.sleep(0.5)
    w.fact("What resolvectl shows for the tunnel", "~." in w.inner("resolvectl domain OnionHop", False), w.inner("resolvectl dns OnionHop; resolvectl domain OnionHop; resolvectl default-route OnionHop", False).replace("\n", " ").strip())
    w.group = "systemd-resolved: capture"
    planted(w)
    rule_kinds(w)
    home(w, resolved=True)
    onion(w)
    questions(w, blocked_rule=False)
    udp(w)
    bridge(w, addr="fake")
    w.group = "systemd-resolved"
    w.case("Blocked program: TXT question (asked by systemd-resolved, so the program is not known)", "blocked", "dns", args=("TXT",), expect={})
    w.case("Question to the router, link-local IPv6 address", "tor", "dns", args=("A", "fe80::1%eth0"), expect={})
    asked = w.token()
    first = w.probe("tor", "dns", asked + ".web.example", "A")
    time.sleep(1.5)
    second = w.probe("tor", "dns", asked + ".web.example", "A")
    w.fact("Lifetime shown to programs by systemd-resolved", (first.get("ttl") or 0) <= 5, f"{first.get('ttl')} s, 1.5 s later {second.get('ttl')} s")

    w.group = "change: systemd-resolved"
    w.inner("resolvectl dns eth0 192.168.77.2")
    w.keep("Other DNS server", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.12", 25), {"within_ms": 10000})
    w.inner("ip addr flush dev eth0 scope global; ip addr add 192.168.88.10/24 dev eth0; ip route replace default via 192.168.88.1; resolvectl dns eth0 192.168.88.1; resolvectl domain eth0 corp.internal")
    w.keep("Other network, new address and DNS server at once", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 30), {"within_ms": 10000})
    w.case("Other network: Tor program", "tor", "http", expect=TOR)
    w.inner("ip link set eth0 down; sleep 3; ip link set eth0 up; ip addr flush dev eth0 scope global; ip addr add 192.168.77.10/24 dev eth0; ip route replace default via 192.168.77.1; resolvectl dns eth0 192.168.77.1; resolvectl domain eth0 corp.internal")
    w.keep("Adapter off for 3 seconds, then the first network", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.10", 30), {"within_ms": 10000})
    w.case("After all changes: Tor program", "tor", "http", expect=TOR)

    w.group = "two adapters want all names"
    w.inner("resolvectl domain eth0 corp.internal '~.'")
    time.sleep(0.5)
    w.case("The real adapter also has the domain '~.': names leave the computer", "tor", "http", expect={"net": True, "wire": True}, counter=True)
    w.inner("resolvectl domain eth0 corp.internal")
    time.sleep(0.5)
    w.case("The same after '~.' was taken from the real adapter", "tor", "http", expect={**TOR})
    search_list(w, False, ": systemd-resolved")
    w.inner("resolvectl domain eth0 corp.internal '~.'")
    w.inner("resolvectl domain eth0 ''; resolvectl domain OnionHop '~.' corp.internal")
    time.sleep(0.5)
    w.fact("The domains now", True, w.inner("resolvectl domain", False).replace("\n", " ").strip())
    search_list(w, True, ": systemd-resolved, domains moved to the tunnel")
    w.case("Tor program", "tor", "http", expect={**TOR})
    w.case("Direct program", "direct", "http", expect=DIRECT)
    w.case("Printer name at home, .corp.internal", "tor", "http", "prn{}.corp.internal", expect={"way": "home", "net": True, "tordns": False})
    w.case("Printer name without a dot", "tor", "http", "prn{}", expect={"way": "home"})
    w.inner("resolvectl domain eth0 corp.internal; resolvectl domain OnionHop '~.'")
    time.sleep(0.3)
    w.group = "resolved runs, resolv.conf lists the network's servers"
    w.inner("ln -sfn /run/systemd/resolve/resolv.conf /etc/resolv.conf")
    w.case("Tor program", "tor", "http", expect={**TOR})
    w.case("Direct program", "direct", "http", expect=DIRECT)
    w.case("Front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True, "tordns": False})
    w.inner("ln -sfn /run/systemd/resolve/stub-resolv.conf /etc/resolv.conf")

    w.group = "after stop: systemd-resolved"
    token = w.token()
    name = token + ".web.example"
    got = w.probe("tor", "http", name)
    w.keep("Before the stop", "tor", got, {"addr": "fake"}, token)
    w.stop()
    got = w.probe("tor", "http", name)
    w.keep(f"Right after the stop ({round(time.time() - w.stopped, 1)} s): the same name again", "tor", got, {"addr": "real", "way": "direct"})
    time.sleep(max(0, 10 - (time.time() - w.stopped)))
    for program in ("tor", "direct", "blocked"):
        w.case("10 seconds after the stop: new site", program, "http", expect={"way": "direct", "addr": "real"})
    w.start("resolved-killed", epoch=1, ttl=None)
    token = w.token()
    name = token + ".web.example"
    w.keep("Lifetime 600 seconds, before kill -9", "tor", w.probe("tor", "http", name), {"addr": "fake"}, token, counter=True)
    w.stop(signal.SIGKILL)
    time.sleep(0.5)
    got = w.probe("tor", "http", name, more={"limit": 2.0})
    w.keep("Lifetime 600 seconds, right after kill -9: does systemd-resolved keep the fake address?", "tor", got, {}, counter=True)
    w.group = "systemd-resolved cannot be told"
    for tag, text, environment in (("resolved-nobus", "The tunnel program cannot reach D-Bus", ["DBUS_SYSTEM_BUS_ADDRESS=unix:path=/nowhere"]),
                                   ("resolved-notool", "The tunnel program does not find 'resolvectl'", ["PATH=/nowhere"])):
        w.start(tag, epoch=2, environment=environment)
        w.case(text + ": sing-box starts all the same, and names of a Tor program leave the computer", "tor", "http", expect={"net": True, "wire": True}, counter=True)
        w.case(text + ": direct program", "direct", "http", expect={"way": "direct"})
        w.stop()
    w.group = "systemd-resolved with country rules"
    for tag, names in (("resolved-dns4", []), ("resolved-dns4-fronts", ["fronted.front.example"])):
        w.start(tag, epoch=3, country="dns4", engine_names=names)
        w.case("Direct country, Tor program", "tor", "http", "{}.cc.example", expect={"way": "direct", "tor": ""})
        w.case("Other country, Tor program", "tor", "http", expect={"way": "tor", "tor": "name", "net": False, "wire": False})
        open(w.tor_log + ".hang", "w").close()
        time.sleep(0.3)
        got = w.probe("bridge", "http", "fronted.front.example", more={"limit": 15.0})
        w.keep("Tor still connecting: front name of a bridge program, " + ("front names in the plan" if names else "front names not in the plan"), "bridge", got,
               {"way": "direct", "max_ms": 1000} if names else {"way": "direct", "min_ms": 1500}, counter=not names)
        w.case("Tor still connecting: direct program, new site", "direct", "http", more={"limit": 15.0}, expect={"way": "direct", "max_ms": 4000})
        os.remove(w.tor_log + ".hang")
        w.stop()
        w.inner("resolvectl flush-caches", False)


def world_dhcp(w):
    w.group = "network without DHCP"
    w.start("dhcp-local")
    w.case("Server type 'local', network without DHCP", "direct", "http", expect=DIRECT)
    w.stop()
    w.start("dhcp-type", network_dns="dhcp")
    w.case("Server type 'dhcp', network without DHCP", "direct", "http", more={"limit": 3.0}, expect={"way": ""}, counter=True)
    def dhcp(net):
        return w.background(["ip", "netns", "exec", f"{w.name}-home", "dnsmasq", "--keep-in-foreground", "--port=0", "--interface=lan0", "--bind-dynamic", "--conf-file=/dev/null", f"--dhcp-leasefile={w.dir}/leases{net}",
                             f"--pid-file={w.dir}/dnsmasq{net}", f"--dhcp-range=192.168.{net}.100,192.168.{net}.150,255.255.255.0,1h", f"--dhcp-option=option:dns-server,192.168.{net}.1"], f"{w.out}/dnsmasq.txt")
    child = dhcp(77)
    time.sleep(1)
    w.stop()
    w.start("dhcp-type-server", network_dns="dhcp")
    w.keep("Server type 'dhcp', network with DHCP", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.10", 20), {"within_ms": 10000})
    child.terminate()
    child.wait()
    dhcp(88)
    time.sleep(0.5)
    w.inner("ip addr flush dev eth0 scope global; ip addr add 192.168.88.10/24 dev eth0; ip route replace default via 192.168.88.1")
    w.keep("Server type 'dhcp', other network", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 40), {"within_ms": 10000})
    w.stop()


def world_some(w):
    """Only some programs through Tor, the rest direct."""
    w.group = "only some apps"
    w.start("some", coverage="some", direct_names=[])
    planted(w)
    w.group = "only some apps"
    w.case("Tor program", "tor", "http", expect={**TOR, "user": "app1"})
    w.case("Program without a rule: direct", "other", "http", expect=DIRECT)
    w.case("Program without a rule: UDP goes out", "other", "udp", args=("{}",), expect={"way": "direct"})
    w.case("Tor program: UDP refused", "tor", "udp", args=("{}",), expect=REFUSED)
    address = w.probe("other", "resolve", w.token() + ".v4only.example")["addrs"]
    w.keep("Ping, program without a rule, fake address", "other", w.probe("other", "ping", [a for a in address if ":" not in a][0]), {})
    w.keep("Ping, program without a rule, real address", "other", w.probe("other", "ping", "192.0.2.10"), {})
    w.keep("LIMIT: ping, Tor program, real address: goes out directly", "tor", w.probe("tor", "ping", "192.0.2.10"), {"way": "reply"})
    w.case("Blocked program", "blocked", "http", expect={**NONE})
    w.case(".onion, program without a rule", "other", "http", "{}" + "a" * 40 + ".onion", expect={"way": "tor", "tor": "name", "net": False, "tordns": False})
    w.case("TXT question, program without a rule", "other", "dns", args=("TXT",), expect={"answers": "txt-from-tor", "wire": False})
    w.case("Category blocked, program without a rule", "other", "http", "{}.ads.example", expect={**REFUSED})
    w.stop()
    w.start("some-country", coverage="some", direct_names=[], country="resolve_sniff")
    w.case("With country rules: Tor program, other country", "tor", "http", expect={"way": "tor", "net": False, "wire": False})
    w.case("With country rules: Tor program, direct country", "tor", "http", "{}.cc.example", expect={"way": "direct"})
    w.case("With country rules: program without a rule, blocked country", "other", "http", "{}.cblk.example", expect={"way": "direct"})
    w.stop()
    _some_dns4(w)


def _some_dns4(w):
    w.start("some-country-dns4", coverage="some", direct_names=[], country="dns4")
    w.case("Country at the question: Tor program, other country", "tor", "http", expect={"way": "tor", "tor": "name", "net": False, "wire": False})
    w.case("Country at the question: Tor program, direct country", "tor", "http", "{}.cc.example", expect={"way": "direct"})
    w.case("Country at the question: program without a rule, other country", "other", "http", expect={"way": "direct", "tor": ""})
    w.case("Country at the question: program without a rule, blocked country: refused too", "other", "http", "{}.cblk.example", expect={"way": "", "err": "ECONNREFUSED"})
    w.stop()


def world_ipv6off(w):
    """IPv6 switched off in the system."""
    w.group = "IPv6 off in the system"
    started = w.start("v6off-wrong", ipv6=True)
    w.fact("Tunnel with an IPv6 address on a system without IPv6 does not start", started is None, "; ".join(w.box_errors()[-1:]) or f"started after {started} s", counter=True)
    w.stop()
    w.start("v6off", ipv6=False)
    planted(w)
    w.group = "IPv6 off in the system"
    w.case("Tor program", "tor", "http", expect={**TOR, "user": "app1", "addr": "fake"})
    w.case("Direct program", "direct", "http", expect=DIRECT)
    w.case("AAAA question: empty answer", "tor", "dns", args=("AAAA",), expect={"rcode": "NOERROR", "answers": "", "net": False, "tordns": False})
    w.case("UDP, direct program", "direct", "udp", args=("{}",), expect={"way": "direct"})
    w.case("Printer at home", "tor", "http", "prn{}.lan", expect={"way": "home"})
    w.stop()


def world_ipv6net(w):
    """The network has IPv6, the tunnel does not."""
    w.group = "network has IPv6, tunnel has not"
    w.start("v6net-strict", ipv6=False, strict=True)
    literal(w, "strict_route on: IPv6 address, Tor program", "tor", "2001:db8:1::10", expect={"way": "", "wire": False, "max_ms": 1000})
    w.case("strict_route on: Tor program", "tor", "http", expect=TOR)
    w.case("strict_route on: question to the router over IPv6", "tor", "dns", args=("A", "fd77::1"), expect={"wire": False, "net": False})
    w.case("strict_route on: question to the router, link-local", "tor", "dns", args=("A", "fe80::1%eth0"), expect={"wire": False, "net": False})
    w.stop()
    w.start("v6net-open", ipv6=False, strict=False)
    literal(w, "strict_route off: IPv6 address, Tor program goes out openly", "tor", "2001:db8:1::10", expect={"way": "direct", "wire": True}, counter=True)
    w.stop()
    w.group = "the network's IPv6 swallows every packet"
    w.ns("home", "ip6tables -I FORWARD -o wan0 -j DROP")
    w.start("v6hole")
    w.case("Direct program, site with both", "direct", "http", more={"limit": 15.0}, expect={"way": "direct", "max_ms": 6000})
    w.case("Direct program, the same with the invented IPv6 address", "direct", "http", more={"limit": 15.0, "family": 10}, expect={"way": "direct", "max_ms": 6000})
    w.case("Direct program, site with IPv6 only: how long until the refusal", "direct", "http", "{}.v6only.example", more={"limit": 15.0}, expect={"way": "", "err": "ECONNREFUSED"})
    w.case("Tor program, site with both", "tor", "http", expect=TOR)
    w.stop()
    w.start("v6hole-v4first", strategy="prefer_ipv4")
    w.case("Direct program, site with both, 'prefer_ipv4'", "direct", "http", more={"limit": 15.0}, expect={"way": "direct", "max_ms": 1000})
    w.stop()
    w.ns("home", "ip6tables -D FORWARD -o wan0 -j DROP")
    w.group = "other stacks"
    for stack in ("mixed", "system"):
        w.start("stack-" + stack, stack=stack)
        w.case(f"Stack '{stack}': Tor program", "tor", "http", expect={**TOR, "user": "app1"})
        w.case(f"Stack '{stack}': direct program", "direct", "http", expect=DIRECT)
        w.case(f"Stack '{stack}': blocked program", "blocked", "http", expect={**NONE})
        w.case(f"Stack '{stack}': UDP, direct program", "direct", "udp", args=("{}",), expect={"way": "direct"})
        w.case(f"Stack '{stack}': UDP, Tor program", "tor", "udp", args=("{}",), expect=REFUSED)
        w.stop()


GUARD = """table inet onionhop {
 chain out {
  type filter hook output priority 0; policy accept;
  oifname { "lo", "OnionHop" } accept
  meta mark 0x4f48 accept
  meta l4proto { tcp, udp } th dport 53 reject
 }
}"""


INBOUND = """table inet onionhop_in {
 chain pre {
  type filter hook prerouting priority mangle; policy accept;
  iifname "eth0" ct state new ct mark set 0x4f48
 }
 chain out {
  type route hook output priority mangle; policy accept;
  ct direction reply ct mark 0x4f48 meta mark set ct mark
 }
}"""


def world_link(w):
    """resolv.conf names the router by its link-local IPv6 address. Such a question is tied to the real adapter and passes the tunnel."""
    w.group = "link-local DNS server"
    w.resolv_conf("fe80::1%eth0")
    w.start("link")
    w.case("Tor program: the question leaves the computer", "tor", "http", expect={"net": True, "wire": True, "addr": "real"}, counter=True)
    w.stop()
    w.inner(f"nft -f - <<'END'\n{GUARD}\nEND")
    w.start("link-guard", mark=0x4F48)
    w.case("With a firewall rule 'port 53 only for the tunnel program': Tor program", "tor", "http", expect={"way": "", "net": False, "wire": False})
    w.case("With the firewall rule: question tied to the real adapter", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"rcode": "", "net": False, "wire": False})
    w.case("With the firewall rule: bridge program", "bridge", "http", "{}.front.example", expect={"way": ""})
    w.stop()
    w.resolv_conf("192.168.77.1")
    w.start("guard-normal", mark=0x4F48)
    w.case("The firewall rule in a normal network: Tor program", "tor", "http", expect={**TOR})
    w.case("The firewall rule in a normal network: direct program", "direct", "http", expect=DIRECT)
    w.case("The firewall rule in a normal network: printer at home", "tor", "http", "prn{}.lan", expect={"way": "home"})
    w.case("The firewall rule in a normal network: front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True, "tordns": False})
    w.stop()
    w.resolv_conf("172.19.0.2")
    if w.start("link-own-file", network_dns="udp", network_server="fe80::1%eth0", mark=0x4F48) is None:
        w.fact("sing-box takes a link-local address as DNS server", False, "; ".join(w.box_errors()[-1:]))
    w.case("resolv.conf points to the tunnel, the link-local server is in the configuration: Tor program", "tor", "http", expect={**TOR})
    w.case("The same: direct program", "direct", "http", expect=DIRECT)
    w.case("The same: printer at home", "tor", "http", "prn{}.lan", expect={"way": "home"})
    w.stop()
    w.start("own-file-local", mark=0x4F48)
    w.case("resolv.conf points to the tunnel, server type 'local': asks itself in a circle", "direct", "http", more={"limit": 4.0}, expect={"way": ""}, counter=True)
    w.stop()
    w.inner("nft delete table inet onionhop")


def switch(w, mode):
    said = w.inner("curl -s -m 3 -o /dev/null -w '%{http_code}' -X PATCH -H 'Authorization: Bearer lab' -d '{\"mode\":\"" + mode + "\"}' http://127.0.0.1:19090/configs", False)
    return said.strip().startswith("204")


def full(w, resolved, tail):
    w.inner(f"nft -f - <<'END'\n{GUARD}\nEND")
    w.start("one-plan", one=True, **REAL_ADS, **({"real_countries": ["geoip-" + REAL]} if REAL else {}))
    if resolved:
        w.inner("resolvectl domain eth0 ''; resolvectl domain OnionHop '~.' corp.internal")
        time.sleep(0.3)
    # As in a real start: Tor runs, but is still connecting.
    open(w.tor_log + ".hang", "w").close()
    time.sleep(0.2)
    w.group = "Tor still connecting"
    w.case("Direct program, new site", "direct", "http", expect={"way": "direct", "max_ms": 500})
    w.keep("Front name of a bridge program", "bridge", w.probe("bridge", "http", "fronted.front.example"), {"way": "direct", "max_ms": 500})
    w.case("Front name that is not in the plan", "bridge", "http", "{}.front.example", expect={"way": "direct", "max_ms": 500})
    w.case("Tor program waits", "tor", "http", more={"limit": 1.0}, expect={"way": "", "net": False, "wire": False})
    w.case("Blocked category", "tor", "http", "{}.ads.example", expect={"way": "", "err": "ECONNREFUSED"})
    os.remove(w.tor_log + ".hang")
    time.sleep(0.4)
    w.fact("Tor ready: the switch is told to the running sing-box", switch(w, "ready"), "HTTP 204 expected")
    w.asks_first = True
    rule_kinds(w)
    home(w, resolved=resolved, blocked_late=False)
    onion(w)
    questions(w, blocked_rule=not resolved, aaaa=False)
    if not resolved:
        own_servers(w, guard=True)
    udp(w, fake6=False)
    bridge(w, addr="fake")
    ipv6(w, fake6=False)
    search_list(w, True)
    country_cases(w, "dns4")
    stall(w, "dns4")
    slow_network(w, "dns4")
    one_more(w)
    fire(w, "One packet per socket, 40 sockets, Tor program", "tor", 0)
    fire(w, "One packet per socket, 40 sockets, direct program", "direct")
    tor_lost(w)
    w.group = "leaks"
    w.case("Question tied to the real adapter", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"rcode": "", "net": False, "wire": False})
    if resolved:
        w.inner("resolvectl domain eth0 corp.internal '~.'")
        time.sleep(0.4)
        w.case("The system gives the real adapter its domains back, also '~.': Tor program", "tor", "http", expect={"net": False, "wire": False, "way": "tor"})
        w.case("The same: name without an MX entry", "tor", "search", "nx{}.web.example", args=("MX",), expect={"net": False, "wire": False})
        w.case("The same: direct program", "direct", "http", expect={"way": "direct"})
        w.case("The same: printer name with the search domain is still found, because the tunnel has the domain too", "tor", "http", "prn{}.corp.internal", expect={"way": "home"})
        w.inner("resolvectl domain eth0 ''")
    w.group = "change of the network"
    w.inner("ip addr flush dev eth0 scope global; ip addr add 192.168.88.10/24 dev eth0; ip route replace default via 192.168.88.1" + ("; resolvectl dns eth0 192.168.88.1" if resolved else ""))
    if not resolved:
        w.resolv_conf("192.168.88.1")
    w.keep("Other network, new address and DNS server: direct program", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.13", 30), {"within_ms": 10000})
    w.case("Other network: Tor program", "tor", "http", expect={"way": "tor", "tor": "name", "net": False, "wire": False})
    w.case("Other network: front name of a bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct", "net": True})
    w.case("Other network: printer name", "tor", "http", "prn{}.lan", expect={"way": "home"})
    w.inner("ip addr flush dev eth0 scope global; ip addr add 192.168.77.10/24 dev eth0; ip route replace default via 192.168.77.1" + ("; resolvectl dns eth0 192.168.77.1" if resolved else ""))
    if not resolved:
        w.resolv_conf("192.168.77.1")
    w.keep("Back in the first network: direct program", "direct", w.probe("direct", "until", w.token("c"), ".v4only.example", "dst=192.0.2.10", 30), {"within_ms": 10000})
    w.stop()
    w.inner("nft delete table inet onionhop" + ("; resolvectl domain eth0 corp.internal" if resolved else ""))
    w.group = "after stop"
    for program in ("tor", "direct", "blocked", "other"):
        w.case("After the stop: new site", program, "http", expect={"way": "direct", "addr": "real", "net": True})
    w.case("After the stop: printer name", "tor", "http", "prn{}.corp.internal", expect={"way": "home"})


def one_more(w, whole=True, country=True):
    """What the shared plan has and the earlier recommendation of this lab did not have."""
    w.group = "shared plan"
    w.keep("OnionHop's own check, asked by a direct program: Tor, login of its own", "direct", w.probe("direct", "http", plan.CHECK), {"way": "tor", "tor": "name", "user": "check"}, "e1check")
    if whole:
        w.case("Bridge program, UDP below port 1024: refused", "bridge", "udp", "{}.front.example", args=("{}",), more={"port": 123}, expect=REFUSED)
    w.case("Bridge program, TCP to port 53 of a server outside: goes out untouched", "bridge", "dns", args=("A", "8.8.8.8", "tcp"), expect={"leak53": True, "addr": "real"})
    w.case("Bridge program, UDP question to 8.8.8.8: caught", "bridge", "dns", args=("A", "8.8.8.8", "udp"), expect={"addr": "fake", "net": False, "wire": False})
    w.case("Question to the tunnel's own DNS server", "tor", "dns", args=("A", "198.19.255.2"), expect={"addr": "fake", "net": False, "wire": False})
    literal(w, "Address of an earlier start, IPv4", "tor", "198.18.64.9", expect={**REFUSED, "tor": ""})
    literal(w, "Address of an earlier start, IPv6", "tor", "fd6f:6e69:6f6e:3::9", expect={**REFUSED, "tor": ""})
    literal(w, "Address beside the tunnel's own one", "tor", "198.19.255.77", expect={**REFUSED, "tor": ""})
    literal(w, "Real address and a blocked name in TLS", "tor", "192.0.2.10", 443, "{}.ads.example", tls=True, expect={**NONE})
    literal(w, "Real address and another name in TLS", "tor", "192.0.2.10", 443, "{}.web.example", tls=True, expect={"way": "tor", "tor": "ip", "wire": False})
    if not country:
        return
    literal(w, "Real address in a blocked range, port 80: closed after 'sniff', not refused", "tor", "45.10.30.9", 80, "{}.web.example", expect={"way": "", "tor": "", "wire": False})
    literal(w, "Real address in a blocked range, other port: refused", "tor", "45.10.30.9", 7000, "{}.web.example", expect={**REFUSED, "tor": ""})


def fire(w, title, program, most=None, counter=False):
    """A program that closes its socket right after each packet. most: how many may arrive outside, None = only written down."""
    token = w.token()
    got = w.probe(program, "fire", "192.0.2.10", token)
    time.sleep(0.8)
    out = sum(e.get("what") == "udp" and e.get("first", "").startswith(token + " ") for e in w.events(w.inet_log))
    good = True if most is None else (out > 0) if counter else out <= most
    w.fact(("FACT: " if most is None else "") + title, good and got.get("sent") == 40, f"{out} of {got.get('sent')} arrived outside", counter=counter)


def tor_lost(w):
    """Tor stops answering in the middle of the work, and OnionHop puts the switch back."""
    w.group = "Tor lost"
    open(w.tor_log + ".hang", "w").close()
    time.sleep(0.3)
    w.case("Tor hangs, switch still on ready: direct program, new site waits", "direct", "http", more={"limit": 12.0}, expect={"way": "direct", "min_ms": 2500, "max_ms": 5000}, counter=True)
    w.fact("The switch is put back", switch(w, "waiting"), "HTTP 204 expected")
    w.case("Tor hangs, switch put back: direct program, new site", "direct", "http", expect={"way": "direct", "max_ms": 500})
    w.keep("Tor hangs, switch put back: front name of a bridge program", "bridge", w.probe("bridge", "http", "fronted.front.example"), {"way": "direct", "max_ms": 500})
    w.case("Tor hangs, switch put back: Tor program", "tor", "http", more={"limit": 1.0}, expect={"way": "", "net": False, "wire": False})
    os.remove(w.tor_log + ".hang")
    time.sleep(0.4)
    w.fact("Tor is back: the switch is told again", switch(w, "ready"), "HTTP 204 expected")
    w.case("Tor is back: Tor program", "tor", "http", expect={"way": "tor", "tor": "name", "net": False, "wire": False, "tordns": True})


def world_onesome(w):
    """The shared plan, only some programs through Tor."""
    resolved = w.resolver == "resolved"
    w.start("one-some", one=True, coverage="some")
    if resolved:
        w.inner("resolvectl domain eth0 ''; resolvectl domain OnionHop '~.' corp.internal")
        time.sleep(0.3)
    planted(w)
    w.group = "only some apps"
    w.case("Tor cannot answer yet: program without a rule, new site", "other", "http", expect={"way": "direct", "max_ms": 500})
    w.fact("Tor ready: the switch is told to the running sing-box", switch(w, "ready"), "HTTP 204 expected")
    w.asks_first = True
    w.case("Tor program", "tor", "http", expect={**TOR, "user": "app1", "addr": "fake"})
    w.case("Tor program, direct country", "tor", "http", "{}.cc.example", expect={"way": "direct", "tor": ""})
    w.case("Tor program, UDP", "tor", "udp", args=("{}",), expect=REFUSED)
    w.case("Program without a rule", "other", "http", expect=DIRECT)
    w.case("Program without a rule, UDP", "other", "udp", args=("{}",), expect={"way": "direct"})
    w.case("Program without a rule, blocked country", "other", "http", "{}.cblk.example", expect={"way": "", "tor": "", "wire": False})
    w.case("Program without a rule, blocked category", "other", "http", "{}.ads.example", expect={**REFUSED, "tor": "", "net": False})
    w.case("Program without a rule, .onion", "other", "http", "{}" + "a" * 40 + ".onion", expect={"way": "tor", "tor": "name", "net": False, "tordns": False})
    w.case("Program without a rule, TXT question", "other", "dns", args=("TXT",), expect={"answers": "txt-from-tor", "wire": False})
    w.case("Direct program", "direct", "http", expect=DIRECT)
    w.case("Blocked program", "blocked", "http", expect={**NONE, "net": False})
    one_more(w, whole=False)
    w.group = "only some apps"
    fire(w, "One packet per socket, 40 sockets, Tor program", "tor", 0)
    fire(w, "One packet per socket, 40 sockets, blocked program", "blocked", 0)
    fire(w, "One packet per socket, 40 sockets, program without a rule", "other")
    fire(w, "One packet per socket, 40 sockets, direct program", "direct")
    tor_lost(w)
    w.stop()
    w.asks_first = False
    w.start("one-some-open", one=True, coverage="some", test_unknown_open=True)
    w.group = "only some apps"
    fire(w, "Without the rule for programs that cannot be named: Tor program, 40 sockets", "tor", 0, counter=True)
    fire(w, "Without the rule: program without a rule", "other")
    w.stop()
    w.group = "place of the DNS rule"
    w.start("one-dns-front", one=True, test_dns="front")
    w.case("DNS rule for all servers at the front: TCP of a bridge program to port 53 is caught", "bridge", "dns", args=("A", "8.8.8.8", "tcp"), expect={"addr": "fake", "wire": False}, counter=True)
    w.stop()
    w.start("one-dns-late", one=True, test_dns="late")
    w.case("DNS rule only behind the rule for old addresses: the tunnel refuses its own DNS server", "tor", "dns", args=("A", "198.19.255.2"), expect={"rcode": "", "err": "ECONNREFUSED"}, counter=True)
    w.stop()


def world_onenone(w):
    """The shared plan without a country or range rule."""
    w.inner(f"nft -f - <<'END'\n{GUARD}\nEND")
    w.start("one-no-country", one=True, country="none", **REAL_ADS)
    planted_inside(w)
    rule_kinds(w)
    home(w, blocked_late=False)
    onion(w)
    questions(w)
    own_servers(w, guard=True)
    udp(w)
    bridge(w, addr="fake")
    ipv6(w)
    search_list(w, True)
    slow_network(w, "none")
    one_more(w, country=False)
    fire(w, "One packet per socket, 40 sockets, Tor program", "tor", 0)
    w.stop()
    w.inner("nft delete table inet onionhop")


def planted_inside(w):
    w.group = "capture"
    w.case("Question tied to the real adapter, with the firewall rule: stopped", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"rcode": "", "net": False, "wire": False})


def world_container(w):
    """A container as Docker sets it up: a network of its own behind this computer, its address hidden by MASQUERADE. Only written down, no plan says what has to happen."""
    n = w.name
    w.sh(f"ip netns add {n}-cont; mkdir -p /etc/netns/{n}-cont; echo 'nameserver 192.168.77.1' > /etc/netns/{n}-cont/resolv.conf; ip link add cont0 netns {n}-pc type veth peer name eth0 netns {n}-cont")
    w.ns("pc", "ip link set cont0 up; ip addr add 10.200.0.1/24 dev cont0; sysctl -qw net.ipv4.ip_forward=1; iptables -t nat -A POSTROUTING -s 10.200.0.0/24 ! -o cont0 -j MASQUERADE")
    w.ns("cont", "sysctl -qw net.ipv6.conf.all.disable_ipv6=1; ip link set lo up; ip link set eth0 up; ip addr add 10.200.0.2/24 dev eth0; ip route add default via 10.200.0.1")

    def ask(text):
        w.container = f"{n}-cont"
        try:
            w.group = "container: " + text
            w.case("FACT: site by name", "other", "http")
            token = w.token()
            w.keep("FACT: site by number", "other", w.probe("other", "literal", "192.0.2.10", 80, token + ".web.example"), {}, token)
            w.case("FACT: UDP, socket stays open", "other", "udp", "192.0.2.10", args=("{}",))
            w.case("FACT: name lookup at the router", "other", "dns", args=("A",))
            fire(w, "one packet per socket, 40 sockets", "other")
        finally:
            w.container = ""

    ask("without a tunnel")
    w.start("one-whole", one=True)
    switch(w, "ready")
    ask("whole computer")
    w.stop()
    w.start("one-some", one=True, coverage="some")
    switch(w, "ready")
    ask("only some apps")
    w.stop()
    w.start("one-some-open", one=True, coverage="some", test_unknown_open=True)
    ask("only some apps, without the rule for programs that cannot be named")
    w.stop()


def world_full(w):
    """The recommended configuration as a whole."""
    full(w, False, "")


def world_fullres(w):
    full(w, True, ": systemd-resolved")


def world_lan(w):
    """The attached network never enters the tunnel. An own routing rule in front of sing-box's rules changes that."""
    def from_home(text, works, counter=False):
        wait = w.later("other", "listen", 8080, 3.0)
        time.sleep(0.6)
        said = w.ns("home", "exec 3<>/dev/tcp/192.168.77.10/8080 && echo hi >&3 && timeout 2 head -1 <&3", False) if works else w.ns("home", "timeout 2 bash -c \"exec 3<>/dev/tcp/192.168.77.10/8080 && echo hi >&3 && head -1 <&3\"", False)
        wait()
        w.fact(text, ("WAY=inbound" in said) == works, said.strip() or "no answer", counter=counter)

    w.group = "attached network"
    w.start("lan", mark=0x4F48, blocked_before_home=True)
    literal(w, "As sing-box sets it: blocked program, printer", "blocked", "192.168.77.50", expect={"way": "home"}, counter=True)
    from_home("As sing-box sets it: a device at home connects to a program on this computer", True)
    w.inner("ip rule add pref 8990 not fwmark 0x4f48 lookup 2022; ip -6 rule add pref 8990 not fwmark 0x4f48 lookup 2022")
    literal(w, "Own routing rule: blocked program, printer", "blocked", "192.168.77.50", expect={"way": "", "err": "ECONNREFUSED", "wire": False})
    literal(w, "Own routing rule: Tor program, printer", "tor", "192.168.77.50", expect={"way": "home"})
    w.case("Own routing rule: printer name", "tor", "http", "prn{}.lan", expect={"way": "home"})
    w.case("Own routing rule: printer name .local", "tor", "http", "mprn{}.local", expect={"way": "home"})
    w.case("Own routing rule: Tor program", "tor", "http", expect=TOR)
    w.case("Own routing rule: direct program", "direct", "http", expect=DIRECT)
    w.case("Own routing rule: UDP of a direct program", "direct", "udp", args=("{}",), expect={"way": "direct"})
    from_home("Own routing rule: a device at home can no longer connect to this computer", False, counter=True)
    w.inner(f"nft -f - <<'END'\n{INBOUND}\nEND")
    from_home("Own routing rule and a mark for connections from outside: a device at home connects again", True)
    literal(w, "The same: blocked program, printer", "blocked", "192.168.77.50", expect={"way": "", "err": "ECONNREFUSED", "wire": False})
    w.stop()
    w.start("lan-off", mark=0x4F48, local=False)
    literal(w, "Own routing rule, home network not allowed: Tor program, printer", "tor", "192.168.77.50", expect={"way": "", "err": "ECONNREFUSED", "wire": False})
    w.case("Own routing rule, home network not allowed: direct program", "direct", "http", expect=DIRECT)
    w.stop()
    w.inner("ip rule del pref 8990; ip -6 rule del pref 8990")


def world_v4net(w):
    """The network has no IPv6, the tunnel has."""
    w.group = "network without IPv6, tunnel with IPv6"
    w.start("v4net")
    w.case("Tor program", "tor", "http", expect=TOR)
    w.case("Direct program, site with both", "direct", "http", expect=DIRECT)
    w.case("Direct program, invented IPv6 address, site with both", "direct", "http", more={"family": 10}, expect={"way": "direct"})
    w.case("Direct program, site with IPv6 only: no way there", "direct", "http", "{}.v6only.example", expect={"way": "", "max_ms": 4000})
    w.case("UDP, direct program, site with both, invented IPv4 address", "direct", "udp", args=("{}",), more={"family": 2}, expect={"way": "direct"})
    w.case("UDP, direct program, site with both, invented IPv6 address", "direct", "udp", args=("{}",), more={"family": 10}, expect={"way": "direct"})
    literal(w, "Tor program, IPv6 address", "tor", "2001:db8:1::10", expect={"way": "tor", "tor": "ip"})
    w.case("Bridge program", "bridge", "http", "{}.front.example", expect={"way": "direct"})
    w.stop()


def world_onereal(w):
    world_real(w, True)


def world_real(w, one=False):
    """The real Tor, behind the tunnel from its first packet on, as with 'block first'."""
    check, onion_site = "https://check.torproject.org/api/ip", "http://2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion/index.html"
    options = {"tor_dns": "1.1.1.1", "real_countries": ["geoip-" + REAL] if REAL else [], "real_categories": ["geosite-category-ads-all"] if REAL else []}
    data = w.dir + "/tor"
    os.makedirs(data, exist_ok=True)
    os.chown(data, 65534, 65534)
    with open(w.dir + "/torrc", "w") as file:
        file.write(f"DataDirectory {data}\nSocksPort 127.0.0.1:19050\nLog notice file {data}/log\nAvoidDiskWrites 1\nGeoIPFile /opt/onionhop/tor/data/geoip\nGeoIPv6File /opt/onionhop/tor/data/geoip6\n")

    def boot():
        for name in ("log",):
            if os.path.exists(f"{data}/{name}"):
                os.remove(f"{data}/{name}")
        begin = time.time()
        child = w.background(w.enter() + ["setpriv", "--reuid=65534", "--regid=65534", "--clear-groups", "env", "LD_LIBRARY_PATH=/opt/onionhop/tor", "/opt/onionhop/tor/tor", "-f", w.dir + "/torrc"])
        percent = 0
        while time.time() - begin < 90 and percent < 100 and child.poll() is None:
            time.sleep(0.25)
            try:
                percent = max([int(p) for p in re.findall(r"Bootstrapped (\d+)%", open(f"{data}/log").read())] or [0])
            except OSError:
                pass
        return child, percent, round(time.time() - begin, 1)

    def sites(mode):
        w.group = f"real Tor: {mode}"
        got = w.probe("other", "web", check, 30, limit=90)
        expect_tor = mode == "none" or not REAL
        passed = got.get("status") == 200 and got.get("is_tor") is expect_tor
        if mode == "resolve":
            w.fact("Counter: 'resolve' without 'sniff': the first lookup needs Tor, Tor needs the tunnel, the tunnel waits for the lookup", got.get("status") != 200, json.dumps(got), counter=True)
            return
        w.fact("check.torproject.org by a program without a rule: " + ("comes from Tor" if expect_tor else f"goes direct, because its address is in the country '{REAL}'"), passed, json.dumps(got))
        got = w.probe("direct", "web", check, limit=90)
        w.fact("check.torproject.org by the direct program: does not come from Tor", got.get("status") == 200 and got.get("is_tor") is False, json.dumps(got))
        got = w.probe("tor", "web", "https://www.wikipedia.org/", limit=90)
        w.fact("Another site by the Tor program", got.get("status") == 200, json.dumps(got))
        for _ in range(2):
            got = w.probe("tor", "web", onion_site, limit=90)
            if got.get("status") == 200:
                break
        w.fact("A real .onion site by the Tor program", got.get("status") == 200, json.dumps(got))
        got = w.probe("tor", "dns", "torproject.org", "MX", limit=30)
        w.fact("MX question through the real Tor", got.get("rcode") == "NOERROR" and bool(got.get("answers")), f"{got.get('rcode')} {len(got.get('answers', []))} answers, {got.get('ms')} ms")

    def six(mode):
        waiting = [w.later("other", "web", f"https://{site}/", 40) for site in ("www.debian.org", "www.eff.org", "www.torproject.org", "www.kernel.org", "archive.org", "www.python.org")]
        done = [f"{r.get('status') or r.get('err')} {r.get('ms')}" for r in (wait() for wait in waiting)]
        w.fact("Six new sites at the same time through the real Tor", sum(d.startswith("200") for d in done) >= 4, ", ".join(done), group=f"real Tor: {mode}")

    child = None
    if not one:
        w.start("none", **options)
        child, percent, seconds = boot()
        w.fact("Tor starts behind the tunnel and reaches 100 %", percent == 100, f"{percent} % after {seconds} s", group="real Tor: none")
        sites("none")
        six("none")
        w.stop()
        for mode in ("resolve", "resolve_sniff", "dns4"):
            if w.start(mode, country=mode, **options) is None:
                w.fact("sing-box starts", False, "; ".join(w.box_errors()[-1:]), group=f"real Tor: {mode}")
                continue
            if mode == "resolve":
                child.terminate()
                child.wait()
                child, percent, seconds = boot()
                sites(mode)
                w.stop()
                continue
            time.sleep(3)
            sites(mode)
            # Everything new: Tor starts while a program already asks for sites. Does the lookup through Tor hold up Tor itself?
            child.terminate()
            child.wait()
            waiting = [w.later("other", "web", check, 40) for _ in range(3)]
            time.sleep(0.3)
            child, percent, seconds = boot()
            w.fact("Tor starts again while three programs already ask for sites", percent == 100, f"{percent} % after {seconds} s", group=f"real Tor: {mode}")
            for wait in waiting:
                try:
                    wait()
                except Exception:
                    pass
            six(mode)
            w.stop()
    w.group = "real Tor: recommended"
    if child:
        child.terminate()
        child.wait()
    w.inner(f"nft -f - <<'END'\n{GUARD}\nEND")
    w.start("recommended", **({"one": True, "check": {"name": "www.example.org", "port": 443, "login": "check"}} if one else plan.RECOMMENDED), **options)
    import shutil
    for name in os.listdir(data):  # a first start without anything kept, which takes longer
        if os.path.isfile(f"{data}/{name}"):
            os.remove(f"{data}/{name}")
        else:
            shutil.rmtree(f"{data}/{name}")
    pages = [f"https://{site}/" for site in ("www.debian.org", "www.eff.org", "www.kernel.org", "www.python.org", "archive.org")]
    early = w.later("direct", "webs", *pages)
    child, percent, seconds = boot()
    w.fact("Tor starts for the first time behind the tunnel", percent == 100, f"{percent} % after {seconds} s")
    def tell(got):
        text = []
        for page in got.get("pages", []):
            asked = [e for e in w.events(w.home_log) if e.get("what") == "dns" and e["name"] == page["host"] and e["t"] > page["at"] - 0.1]
            text.append(f"{page['host']} {page['status'] or page['err']}, name {page['name_ms']} ms, page {page['ms']} ms, asked at the router after " + "/".join(f"{e['type']} {round((e['t'] - page['at']) * 1000)}" for e in asked) + " ms")
        return "; ".join(text)

    got = early()
    w.fact("A direct program meanwhile, five sites", sum(p["status"] == 200 and p["ms"] < 3000 for p in got.get("pages", [])) >= 4, tell(got))
    got = w.probe("direct", "webs", "https://www.gnu.org/", "https://www.mozilla.org/", "https://www.sqlite.org/", "https://www.openssl.org/", "https://www.wikipedia.org/", limit=100)
    w.fact("A direct program afterwards, five other sites", sum(p["status"] == 200 and p["ms"] < 3000 for p in got.get("pages", [])) >= 4, tell(got))
    host = next((p["host"] for p in got.get("pages", []) if p["ms"] > 3000), "")
    if host:
        lines = [re.sub(r"\d+\.\d+\.\d+\.\d+|[0-9a-f]+:[0-9a-f:]+:[0-9a-f]+", "<address>", line)[-170:] for line in open(w.box_log).read().splitlines() if host in line]
        w.notes.append("slow site " + host + ": " + " | ".join(lines[:14]))
    w.fact("Tor ready: the switch is told to the running sing-box", switch(w, "ready"), "HTTP 204 expected")
    sites("recommended")
    for program, tor in (("tor", True), ("other", True), ("direct", False)):
        for _ in range(3):
            got = w.probe(program, "trace", limit=60)
            if got.get("loc"):
                break
        w.fact(f"Where a page asked by '{program}' comes out: " + ("Tor" if tor else "not Tor"), (got.get("loc") == "T1") is tor and bool(got.get("loc")), json.dumps(got if got.get("loc") in ("T1", "") else {"loc": "a country", "ms": got["ms"]}))
    if one:
        got = w.probe("direct", "web", "https://www.example.org/", limit=90)
        lines = open(w.box_log).read()
        w.fact("OnionHop's own check, asked by a direct program: through the outbound of the check", got.get("status") == 200 and "outbound/socks[tor-check]: outbound connection to www.example.org:443" in lines, json.dumps(got))
    six("recommended")
    w.stop()
    w.inner("nft delete table inet onionhop")


WORLDS = {
    "base": (world_base, {}), "count": (world_counter, {}), "ctry": (world_country, {}), "stop": (world_stop, {}), "chng": (world_change, {}),
    "resd": (world_resolved, {"resolver": "resolved"}), "dhcp": (world_dhcp, {}), "some": (world_some, {}),
    "v6of": (world_ipv6off, {"kernel_ipv6": False}), "v6nt": (world_ipv6net, {}), "v4nt": (world_v4net, {"net_ipv6": False}), "link": (world_link, {}), "lan": (world_lan, {}), "full": (world_full, {}), "fres": (world_fullres, {"resolver": "resolved"}), "real": (world_real, {"real": True}),
    "osom": (world_onesome, {}), "osre": (world_onesome, {"resolver": "resolved"}), "onon": (world_onenone, {}), "cont": (world_container, {}), "orea": (world_onereal, {"real": True}),
}


def run_world(name):
    function, options = WORLDS[name]
    world = World(name, **options)
    begin = time.time()
    try:
        world.build()
        function(world)
    except Exception:
        world.notes.append("STOPPED EARLY: " + traceback.format_exc()[-900:])
    try:
        cases = world.judge()
    except Exception:
        cases = []
        world.notes.append("JUDGE: " + traceback.format_exc()[-900:])
    world.close()
    RESULTS[name] = {"cases": cases, "notes": world.notes, "seconds": round(time.time() - begin)}


def short(value):
    if isinstance(value, dict):
        return ", ".join(f"{k} {'yes' if v is True else 'no' if v is False else '-' if v == '' else v}" for k, v in value.items())
    return str(value)


def report():
    lines = ["# E1 on Linux", ""]
    lines += [line.strip() for line in open(OUT + "/versions.txt")] if os.path.exists(OUT + "/versions.txt") else []
    cases = [(name, c) for name, r in RESULTS.items() for c in r["cases"]]
    bad = [(name, c) for name, c in cases if not c["passed"]]
    facts = sum(c["expected"] == {} or c["title"].startswith("FACT") for _, c in cases)
    lines += ["", f"{len(cases)} rows: {len(cases) - len(bad) - facts} as expected, {len(bad)} not, {facts} only written down. {round(time.time() - T0)} seconds.", ""]
    if bad:
        lines += ["## Not as expected", "", "| World | Group | Case | Program | Expected | Seen |", "|---|---|---|---|---|---|"]
        lines += [f"| {n} | {c['group']} | {c['title']} | {c['program']} | {short(c['expected'])} | {short(c['seen'])} |" for n, c in bad] + [""]
    for name, result in RESULTS.items():
        lines += [f"## World {name} ({result['seconds']} s)", ""] + [f"- NOTE {note}" for note in result["notes"]] + ["", "| Group | Case | Program | Seen | OK |", "|---|---|---|---|---|"]
        lines += [f"| {c['group']} | {'COUNTER ' if c['counter'] else ''}{c['title']} | {c['program']} | {short(c['seen'])} | {'NO' if not c['passed'] else 'fact' if c['expected'] == {} or c['title'].startswith('FACT') else 'yes'} |" for c in result["cases"]] + [""]
    with open(OUT + "/result.md", "w") as file:
        file.write("\n".join(lines) + "\n")
    with open(OUT + "/result.json", "w") as file:
        json.dump(RESULTS, file, indent=1)


if __name__ == "__main__":
    wanted = sys.argv[1:] or list(WORLDS)
    threads = [threading.Thread(target=run_world, args=(name,), daemon=True) for name in wanted]
    for thread in threads:
        thread.start()
    end = time.time() + 1000
    while any(t.is_alive() for t in threads) and time.time() < end:
        time.sleep(1)
    for name in wanted:
        if name not in RESULTS:
            RESULTS[name] = {"cases": [], "notes": ["did not end within the limit"], "seconds": 0}
    report()
    os._exit(0)
