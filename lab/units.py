"""Single questions about the rules, without Tor. Every one has a counter test with the rule switched off."""
import json, os, re, signal, subprocess, threading, time
import way
from lib import *

G = "rules"


def seen(m, t0, port, proto=17):
    return m.count(t0, lambda r: r.dport == port and r.proto == proto)


def step(f):
    def inner(*a):
        try:
            f(*a)
        except Exception as e:
            row(G, f.__name__, "runs", f"{type(e).__name__}: {scrub(str(e))[:300]}", False, "broken")
    inner.__name__ = f.__name__
    return inner


@step
def number(m):
    p = sh(["getent", "group", str(GID)])
    row(G, "the group number has no entry in the system", "none", p.stdout.strip() or "none", not p.stdout.strip())
    p = m.block(nft_block())
    row(G, "nft takes a number without an entry", "exit 0", f"exit {p.returncode} {p.stderr.strip()[:200]}", p.returncode == 0)
    out = m.root("nft list chain inet onionhop_block out").stdout
    row(G, "nft shows the number as it is", str(GID), re.search(r"skgid (\S+)", out)[1] if "skgid" in out else out[:100], f"skgid {GID}" in out)
    a = m.user(["setpriv", f"--regid={GID}", "--clear-groups", "id", "-g"])
    b = m.user(["sg", str(GID), "-c", "id -g"])
    c = m.user(["python3", "-c", f"import os\nos.setgid({GID})\nprint(os.getgid())"])
    d = m.user(["unshare", "-U", f"--map-group={GID}", "id", "-g"])
    t0 = time.time()
    e = m.user("unshare -Ur bash -c 'setpriv --regid=%d --clear-groups id -g; id -g'" % GID)
    got = [str(GID) in x.stdout for x in (a, b, c, d, e)]
    row(G, "a normal user cannot take the group number", "setpriv, sg, setgid, user namespace (2 ways) all refused",
        f"got it: {got}; last answers: {(d.stderr or d.stdout).strip()[:90]} / {(e.stderr or e.stdout).strip()[:90]}", not any(got))


@step
def basics(m):
    m.block(nft_block())
    t0 = time.time()
    r1 = m.probe("udp", MARK4, 7101)
    r2 = m.probe("udp", MARK4, 7102, who=GID)
    r3 = m.probe("udp", MARK4, 7103, who="root")
    r4 = m.probe("tcp", MARK4, 7002, who="root")
    row(G, "normal user", "0 packets", f"{seen(m, t0, 7101)}, program sees: {r1}", seen(m, t0, 7101) == 0)
    row(G, "root without the group number", "0 packets", f"{seen(m, t0, 7103)}, program sees: {r3}, TCP: {r4}", seen(m, t0, 7103) == 0)
    row(G, "program with the group number", "goes out", f"{seen(m, t0, 7102)} packets, {r2}", seen(m, t0, 7102) > 0, "counter")
    for refuse, word in ((True, "refused"), (False, "dropped")):
        m.block(nft_block(refuse=refuse))
        a = {f"{p} v{'6' if ':' in d else '4'}": m.probe(p, d, 7002, n=2, timeout=4) for p in ("tcp", "udp") for d in (MARK4, MARK6)}
        fast = "timeout" not in a["tcp v4"] + a["tcp v6"]
        row(G, f"what a program notices when packets are {word}", "quick error" if refuse else "TCP waits", a, fast == refuse, "fact")


@step
def loopback(m):
    m.bg(["python3", "-m", "http.server", "8099", "--bind", "::", "--directory", "/opt/lab/bridges/none"], log="http.log")
    time.sleep(1)
    res = {}
    for lo in (True, False):
        m.block(nft_block(lo=lo))
        res[lo] = {d: m.probe("tcp", d, 8099, n=1, timeout=1.5) for d in ("127.0.0.1", "::1", m.ip4)}
    row(G, "loopback, also to the own address in the home network", "all connected", res[True], all(v == "connected" for v in res[True].values()))
    row(G, "loopback with that rule switched off", "refused", res[False], res[False]["127.0.0.1"] != "connected", "counter")


@step
def home(m):
    m.block(nft_block())
    fe = re.search(r"inet6 (fe80\S+)/64", sh(f"ip -6 -o addr show dev {m.veth} scope link").stdout)[1] + "%eth0"
    web = m.probe("tcp", m.printer, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
    row(G, "home network allowed: a printer page", "answer", web, "answer" in web)
    t0 = time.time()
    m.probe("udp", "224.0.0.251", 5353, n=1)
    row(G, "home network allowed: search for devices (mDNS)", "goes out", seen(m, t0, 5353), seen(m, t0, 5353) > 0)
    ask = [("udp", m.router, 53), ("tcp", m.router, 53), ("tcp", m.router, 853), ("udp", m.router6, 53), ("udp", fe, 53)]
    t0 = time.time()
    u = {f"{p} {'v6 ' if ':' in d else ''}{'link-local ' if 'fe80' in d else ''}{port}": m.probe(p, d, port, n=1, data="dns:u.marker.test") for p, d, port in ask}
    n = m.count(t0, lambda r: r.dport in (53, 853) and r.src.startswith(("10.77", "2001:db8", "fe80")))
    row(G, "port 53 and 853 of the router for a normal program, home network allowed", "0 packets", f"{n}, program sees {u}", n == 0)
    t0 = time.time()
    g = {f"{p} {'v6 ' if ':' in d else ''}{'link-local ' if 'fe80' in d else ''}{port}": m.probe(p, d, port, who=GID, n=1, data="dns:g.marker.test") for p, d, port in ask if port == 53}
    row(G, "the same questions with the group number", "answers", g, all("answer" in v for v in g.values()))
    m.block(nft_block(dns=False))
    t0 = time.time()
    r = m.probe("udp", m.router, 53, n=1, data="dns:u.marker.test")
    row(G, "port 53 rule switched off", "the question gets out", r, "answer" in r, "counter")
    # a home device by a public IPv6 address of the same network
    a = m.probe("tcp", m.router6, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
    m.block(nft_block(more_home6=f", 2001:db8:{m.n}::/64"))
    b = m.probe("tcp", m.router6, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
    row(G, "home device by its public IPv6 address", "refused with the fixed list, answers with the prefix of the adapter in the list", f"{a} / {b}", "ECONN" in a and "answer" in b)
    m.block(nft_block(home=False))
    t0 = time.time()
    r = m.probe("tcp", m.printer, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
    r2 = m.probe("udp", m.router, 53, who=GID, n=1, data="dns:g.marker.test")
    row(G, "home network not allowed", "printer refused, tunnel program still gets names", f"{r} / {r2}", "answer" not in r and "answer" in r2)


def acks(m):
    return open(m.path("dnsmasq.log"), errors="replace").read().count("DHCPACK(")


def renew(m, wait=4):
    a, t0 = acks(m), time.time()
    e = open(m.path("dhcp-events")).read().count("renew")
    os.kill(int(open(m.path("udhcpc.pid")).read()), signal.SIGUSR1)
    time.sleep(wait)
    uni = m.count(t0, lambda r: classify(r) == "dhcp" and r.dst == m.router, 0.1)
    broad = m.count(t0, lambda r: classify(r) == "dhcp" and r.dst == "255.255.255.255", 0.1)
    return acks(m) - a, open(m.path("dhcp-events")).read().count("renew") - e, uni, broad


@step
def dhcp(m, tunnel=""):
    m.block(nft_block(home=False))
    a, e, uni, broad = renew(m)
    row(G, f"DHCP renewal behind the block{tunnel}, home network not allowed", "answered", f"{a} answers, {uni} direct and {broad} broadcast requests, client renewed {e} times", a > 0 and e > 0)
    if not tunnel:
        m.block(nft_block(home=False, dhcp=False))
        a, e, uni, broad = renew(m, 3)
        row(G, "DHCP rule switched off", "direct renewal does not get out", f"{a} answers, {uni} direct and {broad} broadcast requests", uni == 0, "counter")
        m.block(nft_block(home=False))
        renew(m)
        t0 = time.time()
        p = m.root(["python3", "-c", "import socket\ns=socket.socket(socket.AF_INET6,socket.SOCK_DGRAM)\ns.bind(('::',546))\n"
                "s.sendto(b'\\x0b\\0\\0\\1',('ff02::1:2',547,0,socket.if_nametoindex('eth0')))"])
        n = m.count(t0, lambda r: r.dport == 547)
        row(G, "DHCP for IPv6, question to all servers", "goes out", f"{n} {p.stderr.strip()[-120:]}", n > 0)


@step
def neighbours(m):
    res = {}
    # the announcements of the router would teach the kernel its address without a question
    m.root(["nft", "-f", "-"], inp="table inet quiet { chain i { type filter hook input priority 0; icmpv6 type { nd-router-advert, nd-neighbor-solicit } drop; }; }\n")
    for nd in (True, False):
        m.block(nft_block(home=False, nd=nd))
        m.root("ip -6 neigh flush dev eth0; ip -4 neigh flush dev eth0")
        t0 = time.time()
        m.probe("udp", MARK6, 7110 + nd, who=GID, n=2)
        m.probe("udp", MARK4, 7112 + nd, who=GID, n=2)
        time.sleep(2)
        res[nd] = seen(m, t0, 7110 + nd), seen(m, t0, 7112 + nd)
    m.root("nft delete table inet quiet")
    row(G, "IPv6 needs neighbour questions, home network not allowed", "tunnel program reaches IPv6", f"{res[True][0]} packets", res[True][0] > 0)
    row(G, "neighbour rule switched off", "IPv6 dead, IPv4 (ARP) not", f"IPv6 {res[False][0]}, IPv4 {res[False][1]}", res[False][0] == 0 and res[False][1] > 0, "counter")
    m.block(nft_block(home=False))
    m.root("ip -6 neigh flush dev eth0")


@step
def old_connections(m):
    """3.13 lets go on what was connected before."""
    res = {}
    # connection tracking only works where some rule asks for it, as ufw, firewalld and Docker do
    m.root(["nft", "-f", "-"], inp="table inet tracked { chain i { type filter hook input priority 0; ct state established accept; }; }\n")
    for est in (False, True):
        m.root("nft delete table inet onionhop_block 2>/dev/null; true")
        p = m.bg(["python3", "-c", "import socket,time\ns=socket.create_connection(('%s',7005))\nwhile 1:\n s.send(b'x'*10); time.sleep(.05)" % MARK4], user=True)
        time.sleep(1)
        m.block(nft_block(established=est, refuse=True))
        time.sleep(0.2)
        t0 = time.time()
        time.sleep(1.5)
        res[est] = seen(m, t0, 7005, 6)
        p.kill()
    m.root("nft delete table inet tracked")
    row(G, "a connection from before the block", "cut", f"{res[False]} packets", res[False] == 0)
    row(G, "with the 3.13 rule 'established is allowed'", "it goes on outside", f"{res[True]} packets", res[True] > 0, "counter")


@step
def rewritten(m):
    """A rule of somebody else that sends a home address somewhere else (NAT on the way out)."""
    p = m.root(["nft", "-f", "-"], inp=f"table ip othernat {{ chain o {{ type nat hook output priority -100; ip daddr {m.printer} udp dport 7120-7121 dnat to {MARK4}; }}; }}\n")
    res = {}
    for prio, port in ((100, 7120), (-200, 7121)):
        q = m.block(nft_block(priority=prio))
        t0 = time.time()
        said = m.probe("udp", m.printer, port)
        res[prio] = m.count(t0, lambda r: r.dst == MARK4 and r.dport == port)
    open(f"{way.OUTDIR}/rewritten.txt", "w").write(f"{p.returncode} {p.stderr}\n{q.returncode} {q.stderr}\n{said}\n" + m.root("nft list ruleset; ip route").stdout
                                                   + "\n".join(str(r[1:]) for r in m.records(t0) if r.dport == port))
    m.root("nft delete table ip othernat")
    row(G, "address rewritten by another program, block at priority 100", "0", res[100], res[100] == 0)
    row(G, "the same with the block before the rewriting (-200)", "gets out", res[-200], res[-200] > 0, "counter")


@step
def other_rules(m):
    """The block must not open what somebody else has closed."""
    res = {}
    m.root(["nft", "-f", "-"], inp="table inet somebody { chain o { type filter hook output priority 0; udp dport 7130 drop; }; }\n")
    m.block(nft_block())
    t0 = time.time()
    m.probe("udp", MARK4, 7130, who=GID)
    m.probe("udp", MARK4, 7131, who=GID)
    a, b = seen(m, t0, 7130), seen(m, t0, 7131)
    m.release()
    m.root("nft delete table inet somebody")
    row(G, "nft: a port somebody else has closed stays closed, also for the tunnel program", "0, another port goes", f"{a}, {b}", a == 0 and b > 0)
    m.root("iptables -A OUTPUT -p udp --dport 7132:7133 -j DROP")
    for ok, port in (("RETURN", 7132), ("ACCEPT", 7133)):
        p = m.root(["iptables-restore", "--noflush", "-w", "5"], inp=ipt_block(ok=ok))
        t0 = time.time()
        said = m.probe("udp", MARK4, port, who=GID)
        res[ok] = seen(m, t0, port)
        open(f"{way.OUTDIR}/iptables-{ok}.txt", "w").write(f"{p.returncode} {p.stderr}\n{said}\n" + m.root("iptables -L OUTPUT -v -n; iptables -L ONIONHOP_BLOCK -v -n; nft list ruleset").stdout)
        m.root(["iptables-restore", "--noflush", "-w", "5"], inp=ipt_release())
    m.root("iptables -D OUTPUT -p udp --dport 7132:7133 -j DROP")
    row(G, "iptables with RETURN: a port somebody else has closed stays closed", "0", res["RETURN"], res["RETURN"] == 0)
    row(G, "iptables with ACCEPT", "opens it", res["ACCEPT"], res["ACCEPT"] > 0, "counter")


@step
def with_ufw(m):
    """The firewall program of Ubuntu beside the block."""
    m.release()
    on = m.root("ufw --force enable; ufw status | head -1", timeout=60)
    active = "Status: active" in on.stdout
    for kind in ("nft", "iptables"):
        f = way.Fire(m, kind)
        f.on()
        got = {}
        for word, cmd in (("ufw reload", "ufw reload"), ("a new rule", "ufw allow 22/tcp"), ("ufw disable", "ufw disable"), ("ufw enable", "ufw --force enable")):
            m.root(cmd, timeout=60)
            t0 = time.time()
            m.probe("udp", MARK4, 7153)
            got[word] = f"{'block there' if f.read_back() else 'block GONE'}, {seen(m, t0, 7153)} packets out"
        before = m.root("ufw status").stdout
        f.off()
        row(G, f"block by {kind} beside ufw", "written down", f"{got}, ufw active: {active} {scrub(on.stderr)[-100:]}, unchanged after release: {before == m.root('ufw status').stdout}",
            active and (kind == "iptables" or not any("GONE" in v for v in got.values())), "fact" if kind == "iptables" else "case")
    m.root("ufw --force reset; nft flush ruleset", timeout=60)
    m.block(nft_block())


FAST = """
import socket, time, sys
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
end = time.time() + float(sys.argv[2]); n = 0
while time.time() < end:
    try: s.sendto(b'x', ('198.51.100.77', int(sys.argv[1])))
    except OSError: pass
    n += 1; time.sleep(0.0002)
print(n)
"""


@step
def replace(m):
    """A new version of the rules (home network on or off) without an open moment."""
    def loop(port, fn):
        m.block(nft_block())
        out = {}
        th = threading.Thread(target=lambda: out.update(n=m.user(["python3", "-c", FAST, str(port), "4"]).stdout.strip()))
        t0 = time.time()
        th.start()
        n = 0
        while th.is_alive():
            fn(n)
            n += 1
        th.join()
        return seen(m, t0, port), out.get("n"), n
    a = loop(7140, lambda i: m.block(nft_block(home=i % 2 == 0)))
    row(G, "rules replaced in one step while a program sends", "0", f"{a[0]} of {a[1]} tries, {a[2]} replacements", a[0] == 0 and a[2] > 10)

    def two(i):
        m.root("nft delete table inet onionhop_block")
        m.block(nft_block(delete_first=False))
    b = loop(7141, two)
    row(G, "delete and add as two commands", "gets out in between", f"{b[0]} of {b[1]} tries, {b[2]} replacements", b[0] > 0, "counter")
    m.block(nft_block())


@step
def flushed(m):
    """Another program empties all rules, as 'systemctl restart nftables' does."""
    m.block(nft_block())
    log = m.path("monitor.log")
    mon = m.bg(["stdbuf", "-oL", "nft", "monitor"], log="monitor.log")
    time.sleep(0.7)
    t0 = time.time()
    m.root("nft flush ruleset")
    told = wait_for(lambda: "delete table inet onionhop_block" in open(log).read(), 3, 0.01)
    dt = time.time() - t0
    m.probe("udp", MARK4, 7150)
    n = seen(m, t0, 7150)
    row(G, "somebody runs 'nft flush ruleset'", "written down: is the block gone?", f"{n} packets get out; nft monitor told it: {bool(told)} after {dt:.2f} s", True, "fact")
    mon.kill()
    # the helper listens and sets the block again
    m.block(nft_block())
    p = subprocess.Popen(m.enter(["nft", "monitor"]), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    children.append(p)
    again = []

    def watch():
        for line in p.stdout:
            if "delete table inet onionhop_block" in line:
                m.block(nft_block(delete_first=False))
                again.append(time.time())
    threading.Thread(target=watch, daemon=True).start()
    out, gaps = {}, []
    th = threading.Thread(target=lambda: out.update(n=m.user(["python3", "-c", FAST, "7152", "5"]).stdout.strip()))
    t1 = time.time()
    th.start()
    for _ in range(5):
        time.sleep(0.8)
        k, a = len(again), time.time()
        m.root("nft flush ruleset")
        if wait_for(lambda: len(again) > k, 3, 0.002):
            gaps.append(round(1000 * (again[-1] - a)))
    th.join()
    p.kill()
    n = seen(m, t1, 7152)
    row(G, "helper listens to 'nft monitor' and sets the block again, 5 times emptied by somebody else", "5 times back, below half a second", f"back after {gaps} ms, {n} of {out.get('n')} packets of a fast sender got out", len(gaps) == 5 and max(gaps) < 500)
    row(G, "read back after that", "true", way.Fire(m, "nft").read_back(), way.Fire(m, "nft").read_back())
    m.release()
    row(G, "read back notices the missing block", "false", way.Fire(m, "nft").read_back(), not way.Fire(m, "nft").read_back(), "counter")
    # a table with an owner: others cannot empty it, but it lives only as long as the program that made it (or longer with 'persist')
    for flags in ("owner", "owner, persist"):
        text = nft_block(flags=flags, delete_first=False).replace("\n", "; ") + "\n"    # interactive nft wants one line
        fifo = m.path("owner.nft")
        open(fifo, "w").write(text)
        p = m.bg(f"(cat {fifo}; sleep 100) | nft -i", log="owner.log")
        time.sleep(1)
        there = "onionhop_block" in m.root("nft list tables").stdout
        if not there:
            row(G, f"table with 'flags {flags}'", "written down", "not taken: " + open(m.path("owner.log")).read()[-150:].replace("\n", " "), True, "fact")
            sh(["pkill", "-f", fifo])
            continue
        m.root("nft flush ruleset")
        t0 = time.time()
        m.probe("udp", MARK4, 7151)
        n = seen(m, t0, 7151)
        still = "onionhop_block" in m.root("nft list tables").stdout
        for q in sh("pgrep -f '^nft -i$'").stdout.split():
            os.kill(int(q), signal.SIGKILL)
        time.sleep(0.5)
        after = "onionhop_block" in m.root("nft list tables").stdout
        row(G, f"table with 'flags {flags}'", "written down", f"survives 'flush ruleset' of others: {still}, {n} packets got out; still there after kill -9 of its owner: {after}", True, "fact")
        m.root("nft delete table inet onionhop_block")
    open(m.path("owner.log"), "w").close()


@step
def tunnel_alone(m):
    """Without the block the tunnel holds only programs that do not bind to the adapter."""
    m.root("nft delete table inet onionhop_block 2>/dev/null; true")
    took = m.start_tunnel(singbox(direct=["/opt/lab/direct-python"]))
    rules = m.root("ip -4 rule; echo; ip -6 rule; echo; ip route show table 2022").stdout
    open(f"{way.OUTDIR}/routing-with-tunnel.txt", "w").write(rules)
    for word, block in (("without the block", False), ("with the block", True)):
        if block:
            m.block(nft_block())
        base = 7160 + 10 * block
        t0 = time.time()
        r = [m.probe("udp", MARK4, base), m.probe("udp", MARK4, base + 1, dev="eth0"), m.probe("udp", MARK4, base + 2, src=m.ip4),
             m.probe("tcp", MARK4, 7002, dev="eth0"), m.probe("udp", MARK6, base + 3, dev="eth0")]
        n = [seen(m, t0, base), seen(m, t0, base + 1), seen(m, t0, base + 2), seen(m, t0, 7002, 6), seen(m, t0, base + 3)]
        text = f"plain {n[0]}, bound to the adapter {n[1]}, bound to its address {n[2]}, TCP bound to the adapter {n[3]}, IPv6 bound to the adapter {n[4]}"
        if block:
            row(G, "tunnel with the block: programs that bind to the adapter", "all 0", text, sum(n) == 0)
        else:
            row(G, "tunnel without the block: programs that bind to the adapter", "they get past the tunnel", text, n[0] == 0 and min(n[1:]) > 0, "counter")
    got = m.user(["curl", "-sS", "-m", "10", "http://page.test/"])
    row(G, "a page by name goes to the SOCKS port of Tor", "through!", (got.stdout + got.stderr).strip()[-100:], "through!" in got.stdout)
    r = m.probe("udp", MARK4, 7161, n=2, data="wait")
    r2 = m.probe("tcp", MARK4, 7002, n=2)
    row(G, "what a program notices in the tunnel", "UDP refused at once", f"UDP: {r}; TCP that Tor cannot reach: {r2}", "ECONNREFUSED" in r, "fact")
    d = m.user(["curl", "-sS", "-m", "5", "http://printer.lan:8080/"])
    row(G, "a name at home with tunnel and block", "hello", (d.stdout + d.stderr).strip()[-80:], "hello" in d.stdout)
    t0 = time.time()
    dns = m.probe("udp", m.router, 53, data="dns:v.marker.test", n=1)
    n = m.count(t0, lambda r: "v.marker.test" in r.name)
    row(G, "a question to the router with the tunnel up", "answered by the tunnel, 0 outside", f"{dns}, {n} outside", "answer" in dns and n == 0)
    # a program that asks and does not wait: the kernel answers the late answer with an error message to the "router"
    res = {}
    for word, own in (("held", TUN4), ("free", "")):
        m.block(nft_block(tun4=own, late=bool(own)))
        t0 = time.time()
        for i in range(20):
            m.user(["python3", "-c", "import socket\ns=socket.socket(2,2)\ns.sendto(bytes.fromhex('123401000001000000000000')"
                    f"+bytes([{len(word) + 1}])+b'{word}x'+bytes([6])+b'marker'+bytes([4])+b'test'+bytes([0,0,1,0,1]),('{m.router}',53))"])
        res[word] = m.count(t0, lambda r: r.proto == 1 and word in r.name, 1)
    m.block(nft_block())
    row(G, "error messages of the kernel with the name of the question, sender = address of the tunnel, held back by address", "0", res["held"], res["held"] == 0)
    row(G, "the same without the rule for the address of the tunnel", "they go to the router", res["free"], res["free"] > 0, "counter")


@step
def behind_the_router(m):
    """A private address that is not in the attached network goes into the tunnel and out again by the tunnel program, which the block lets out."""
    m.block(nft_block())
    for dot, word in ((False, "no rule for it in the tunnel program"), (True, "port 853 at home refused in the tunnel program")):
        m.stop_tunnel()
        m.start_tunnel(singbox(direct=["/opt/lab/direct-python"], dot=dot))
        t0 = time.time()
        said = {f"{p} {port}": m.probe(p, BEHIND, port, n=1, data=d) for p, port, d in (("tcp", 853, "x"), ("udp", 853, "x"), ("udp", 53, "dns:b.marker.test"), ("tcp", 8080, "GET / HTTP/1.0\r\n\r\n"))}
        n = {port: m.count(t0, lambda r: r.dst == BEHIND and r.dport == port, 0.3) for port in (853, 53, 8080)}
        row(G, f"DNS over TLS to a server at home that is not in the attached network, block and tunnel on, {word}", "0, its page answers" if dot else "gets out",
            f"port 853: {n[853]}, port 53: {n[53]}, page: {n[8080]} packets outside; program sees {said}", n[53] == 0 and n[8080] > 0 and (n[853] == 0) == dot, "case" if dot else "counter")
    m.stop_tunnel()
    m.start_tunnel(singbox(direct=["/opt/lab/direct-python"]))


@step
def direct_program(m):
    """A program that is set to direct: all of its data has to arrive although it closes at once."""
    m.block(nft_block())
    sh("cp /usr/bin/python3 /opt/lab/direct-python; chmod 755 /opt/lab/direct-python")
    m.root("tc qdisc add dev eth0 root tbf rate 4mbit burst 16kb latency 2s")
    try:
        size = 1500000
        for i in "12":
            m.user(["/opt/lab/direct-python", f"{HERE}/orphan.py", "tunnel" + i, str(size), "-", "0"])
            m.block(nft_block(allow="gid"))
            m.root(["python3", f"{HERE}/orphan.py", "raw-gid" + i, str(size), "eth0", "0"], gid=GID)
            time.sleep(4)
            m.block(nft_block(allow="mark"))
            m.root(["python3", f"{HERE}/orphan.py", "raw-mark" + i, str(size), "eth0", str(MARK)])
            time.sleep(4)
            c = m.root("nft list chain inet onionhop_block out; nft list chain inet onionhop_block refuse").stdout
            open(f"{way.OUTDIR}/slow-line-mark.txt", "a").write(c)
            m.block(nft_block(allow="gid+ct"))
            m.root(["python3", f"{HERE}/orphan.py", "raw-gid-ct" + i, str(size), "eth0", "0"], gid=GID)
            time.sleep(4)
            m.release()
            m.root(["python3", f"{HERE}/orphan.py", "no-block" + i, str(size), "eth0", "0"], gid=GID)
            time.sleep(4)
            m.block(nft_block())

        def got():
            try:
                d = [json.loads(l) for l in open(f"{W}/sink.log")]
            except FileNotFoundError:
                return {}
            return {x["tag"]: (x["bytes"], x["end"]) for x in d}
        wait_for(lambda: len(got()) >= 10, 45, 0.5)
        r = got()
        both = lambda k: (r.get(k + "1"), r.get(k + "2"))
        full = lambda k: all((x or [0])[0] == size for x in both(k))
        row(G, "direct program sends 1.5 MB over a slow line and closes at once (through the tunnel program)", f"2 x {size}", both("tunnel"), full("tunnel"))
        row(G, "a socket closed at once with data waiting, no block", f"2 x {size}", both("no-block"), full("no-block"), "counter")
        row(G, "the same behind the block, rule by group", "written down", both("raw-gid"), True, "fact")
        row(G, "the same, rule by firewall mark", "written down", both("raw-mark"), True, "fact")
        row(G, "the same, rule by group plus a mark on the connection", f"2 x {size}", both("raw-gid-ct"), full("raw-gid-ct"))
    finally:
        m.root("tc qdisc del dev eth0 root")
        m.block(nft_block())


@step
def wrong_owner(m):
    """The tunnel program finds out by the port of the sender which program sent a packet. What if that socket is closed already?"""
    os.makedirs("/opt/lab/race", exist_ok=True)
    holder = "/opt/lab/race/holder"
    sh(f"cp /usr/bin/python3 {holder}; chmod -R a+rX /opt/lab/race")
    m.stop_tunnel()
    for how, uid, words in (("plan", 0, "rules of the plan (everything of Tor's programs goes out)"),
                            ("tcp", 0, "only TCP of Tor's programs, names by a list"),
                            ("tcp+udp", 0, "the same plus UDP from port 1024 on (Snowflake)"),
                            ("uid", ENGINE_UID, "Tor's programs by a user number of their own")):
        m.block(nft_block(engine_uid=uid))
        m.start_tunnel(singbox(engine=[holder], how=how, names=["bridge.example"]))
        log = m.path("holder.log")
        open(log, "w").close()
        h = m.bg((["setpriv", f"--reuid={uid}", f"--regid={uid}", "--clear-groups"] if uid else []) + [holder, f"{HERE}/owner.py", "hold"], user=not uid, log="holder.log")
        ready = wait_for(lambda: "ready" in open(log).read(), 10)
        t0 = time.time()
        said = m.user(["python3", f"{HERE}/owner.py", "send", m.router])
        said = (said.stdout or said.stderr).strip()[-100:]
        time.sleep(0.5)
        rec = [r for r in m.records(t0) if r.out and r.proto == 17]
        syn = {p: sum(r.out and r.proto == 6 and r.dport == p and r.flags & 18 == 2 for r in m.records(t0 - 6)) for p in (7005, 7002, 7006, 7012)}
        n = {w: (sum(r.dport == p for r in rec), sum(r.dport == 53 and w in r.name for r in rec)) for w, p in (("gone", 7301), ("open", 7302))}
        h.kill()
        sh(["pkill", "-KILL", "-f", f"^{holder} "])
        m.stop_tunnel()
        text = f"socket closed at once: {n['gone'][0]} datagrams and {n['gone'][1]} questions; socket kept open: {n['open'][0]} and {n['open'][1]} (of 300 each)"
        if not ready:
            text = "holder did not start: " + open(log).read()[-200:]
        row(G, f"packets of a stranger that go out because Tor's program has the same port: {words}", "0", text,
            ready and (sum(n["gone"]) > 0 if how == "plan" else n["gone"][1] == 0 if how == "tcp+udp" else sum(n["gone"]) + sum(n["open"]) == 0),
            "counter" if how == "plan" else "case")
        row(G, f"TCP of a stranger, 100 connections each: {words}", "0, and the bridge program's own are seen",
            f"from exactly the port of a connection of the bridge program: {syn[7002]}, the same and closed at once: {syn[7006]}, free port and closed at once: {syn[7012]}; "
            f"first packets of the bridge program itself: {syn[7005]}; {said}", syn[7002] + syn[7006] + syn[7012] == 0 and syn[7005] >= 100)
    m.block(nft_block())
    m.start_tunnel(singbox())


@step
def helper_dies(m):
    os.kill(m.helper.pid, signal.SIGKILL)
    time.sleep(1)
    alive = os.path.exists(f"/proc/{m.sb_pid}")
    t0 = time.time()
    r = m.probe("udp", MARK4, 7170, dev="eth0")
    p = m.user(["curl", "-sS", "-m", "10", "http://page.test/"]).stdout.strip()
    row(G, "the helper is killed with -9", "block stays", f"tunnel program goes on: {alive}, page: {p or 'none'}, program bound to the adapter: {seen(m, t0, 7170)} outside ({r}), read back: {way.Fire(m, 'nft').read_back()}",
        seen(m, t0, 7170) == 0 and way.Fire(m, "nft").read_back())


@step
def leftovers(m):
    """What a dead tunnel program leaves, and that a repair can take it away."""
    got = m.user(["getent", "ahostsv6", "page.test"]).stdout.split()
    got = next((x for x in got if x.startswith("fd6f:")), "")
    m.kill9()
    time.sleep(0.5)
    res = {}
    for fake in (True, False):
        m.block(nft_block(fake=fake))
        t0 = time.time()
        said = m.probe("tcp", got, 7176 + fake, n=2, timeout=1), m.probe("udp", got, 7178 + fake, n=2)
        res[fake] = m.count(t0, lambda r: r.dst.startswith("fd6f:")), said
    m.block(nft_block())
    row(G, "program keeps an invented IPv6 address after the tunnel program died", "0, refused at once", f"{got}: {res[True]}", bool(got) and res[True][0] == 0)
    row(G, "the same without the rule for invented addresses (they lie in fc00::/7)", "goes to the router as 'home network'", f"{res[False]}", res[False][0] > 0, "counter")
    left = m.root("ip -4 rule; ip -6 rule").stdout
    n = len(re.findall(r"^90[01]\d:", left, re.M))
    m.release()
    r = m.probe("tcp", m.printer, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
    r2 = m.probe("udp", m.router, 53, n=1, data="dns:w.marker.test")
    t0 = time.time()
    m.probe("udp", MARK4, 7180)
    row(G, "after kill -9 without a new start, block lifted", "written down", f"{n} routing rules left; internet {seen(m, t0, 7180)} packets, home page {r}, names {r2}", True, "fact")
    m.root("for p in $(seq 9000 9010); do while ip -4 rule del priority $p 2>/dev/null; do :; done; while ip -6 rule del priority $p 2>/dev/null; do :; done; done")
    left = m.root("ip -4 rule; ip -6 rule").stdout
    row(G, "leftover routing rules taken away by priority 9000 to 9010", "0 left", len(re.findall(r"^90[01]\d:", left, re.M)), not re.search(r"^90[01]\d:", left, re.M))


@step
def by_mark(m):
    """Second plan: the tunnel program marks its packets, group 0."""
    m.block(nft_block(allow="mark"))
    took = m.start_tunnel(singbox(direct=["/opt/lab/direct-python"], mark=MARK), gid=0)
    t0 = time.time()
    r = m.user(["/opt/lab/direct-python", f"{HERE}/probe.py", "tcp", m.printer.replace(".50", ".50"), "8080", "1", "3", "-", "-", "0", "GET / HTTP/1.0\r\n\r\n"]).stdout.strip()
    r2 = m.user(["/opt/lab/direct-python", f"{HERE}/probe.py", "tcp", MARK4, "7021", "1", "3", "-", "-", "0", "GET / HTTP/1.0\r\n\r\n"]).stdout.strip()
    p = m.user(["curl", "-sS", "-m", "8", "http://page.test/"]).stdout.strip()
    u = m.probe("udp", MARK4, 7190, mark=MARK, n=1)
    x = m.probe("udp", MARK4, 7191, dev="eth0")
    row(G, "second plan: firewall mark instead of the group", "direct program gets out, others not",
        f"direct: {r2}, page: {p}, normal user bound to the adapter: {seen(m, t0, 7191)}, normal user sets the mark: {u}",
        "answer" in r2 and "through" in p and seen(m, t0, 7191) == 0 and "EPERM" in u)
    m.stop_tunnel()


@step
def without_ipv6(m):
    m.root("sysctl -qw net.ipv6.conf.all.disable_ipv6=1 net.ipv6.conf.default.disable_ipv6=1")
    p = m.block(nft_block())
    res = {}
    for v6 in (True, False):
        try:
            res[v6] = m.start_tunnel(singbox(v6=v6))
        except Exception as e:
            res[v6] = str(e)
        log = re.sub(r"\x1b\[[0-9;]*m", "", open(m.path("sing-box.log"), errors="replace").read())
        fatal = [scrub(l)[-160:] for l in log.splitlines() if "FATAL" in l][-1:]
        res[v6] = f"{res[v6]:.1f} s" if isinstance(res[v6], float) else f"no: {fatal}"
        m.stop_tunnel()
    row(G, "machine with IPv6 switched off: block loads", "exit 0", f"exit {p.returncode} {p.stderr.strip()[:100]}", p.returncode == 0)
    row(G, "machine with IPv6 switched off: tunnel program", "starts without an IPv6 address", f"with address: {res[True]}; without: {res[False]}", "no" not in res[False], "fact")
    m.root("sysctl -qw net.ipv6.conf.all.disable_ipv6=0 net.ipv6.conf.default.disable_ipv6=0")


@step
def empty_start(m):
    """iptables on a machine that had no rules at all: what stays?"""
    m.root("nft flush ruleset")
    a = m.snapshot()
    for v6 in (False, True):
        m.root([("ip6" if v6 else "ip") + "tables-restore", "--noflush", "-w", "5"], inp=ipt_block(v6))
    t0 = time.time()
    m.probe("udp", MARK4, 7195)
    n = seen(m, t0, 7195)
    for v6 in (False, True):
        m.root([("ip6" if v6 else "ip") + "tables-restore", "--noflush", "-w", "5"], inp=ipt_release())
    b = m.snapshot()
    d = {k: sorted(set(a[k].splitlines()) ^ set(b[k].splitlines())) for k in a if a[k] != b[k]}
    row(G, "iptables block on a machine without any rules, after the release", "written down", f"blocked: {n == 0}; difference: {d or 'none'}", n == 0, "fact")
    m.root("for c in iptables ip6tables; do $c -X OUTPUT; $c -X FORWARD; done")
    row(G, "the empty chains taken away with 'iptables -X OUTPUT' and 'FORWARD'", "written down", m.root("nft list ruleset").stdout.replace("\n", " ") or "nothing left", True, "fact")


def run(n):
    m = Machine(n, "rules")
    m.up()
    m.bg(["python3", f"{HERE}/fakesocks.py", m.path("socks.log")], user=True, log="socks.out")
    sh("cp /usr/bin/python3 /opt/lab/direct-python; chmod 755 /opt/lab/direct-python")
    try:
        for f in (number, basics, loopback, home, dhcp, neighbours, old_connections, rewritten, other_rules, with_ufw, replace, flushed,
                  tunnel_alone):
            f(m)
        dhcp(m, " with the tunnel up")
        for f in (behind_the_router, direct_program, wrong_owner, helper_dies, leftovers, by_mark, without_ipv6, empty_start):
            f(m)
    finally:
        way.save_logs(m, "rules")
