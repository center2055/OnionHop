"""One way to Tor behind the closed block: block, tunnel program, read back, Tor, page, kill -9, start again, release."""
import collections, json, os, re, signal, time
from lib import *

LIMIT = {"direct": 150, "obfs4": 200, "webtunnel": 200, "snowflake": 300}


class Fire:
    """The kinds of block: nftables, iptables with the nft kernel part, iptables with the old kernel part."""
    def __init__(self, m, kind, engine_uid=0, home=True):
        self.m, self.kind, self.engine_uid, self.home = m, kind, engine_uid, home
        self.suffix = "-legacy" if kind == "iptables-legacy" else ""

    def user_rules(self):
        """Rules somebody else has already set. They have to be the same afterwards."""
        if self.kind == "nft":
            self.m.root(["nft", "-f", "-"], inp="table inet somebody {\n chain in { type filter hook input priority 0; policy drop;"
                        " iifname lo accept\n ct state established,related accept\n icmpv6 type { nd-router-advert, nd-neighbor-solicit,"
                        " nd-neighbor-advert } accept\n udp dport 68 accept\n }\n chain o { type filter hook output priority 0; policy accept;"
                        " udp dport 7040 drop\n }\n}\n")
            return
        for c in ("iptables", "ip6tables"):
            c += self.suffix
            self.m.root(f"{c} -A INPUT -i lo -j ACCEPT; {c} -A INPUT -m conntrack --ctstate ESTABLISHED,RELATED -j ACCEPT; "
                        f"{c} -A OUTPUT -p udp --dport 7040 -j DROP; {c} -A FORWARD -p udp --dport 7041 -j DROP; "
                        f"{c} -A INPUT -p udp --dport 68 -j ACCEPT; "
                        + (f"{c} -A INPUT -p ipv6-icmp -j ACCEPT; " if c.startswith("ip6") else "") + f"{c} -P INPUT DROP")

    def on(self):
        if self.kind == "nft":
            p = self.m.block(nft_block(engine_uid=self.engine_uid, home=self.home))
            return p.returncode == 0, p.stderr.strip()[:200]
        out = []
        for v6 in (False, True):
            c = ("ip6tables" if v6 else "iptables") + self.suffix + "-restore"
            p = self.m.root([c, "--noflush", "-w", "5"], inp=ipt_block(v6, home=self.home))
            out.append((p.returncode, p.stderr.strip()[:200]))
        return all(o[0] == 0 for o in out), str([o[1] for o in out if o[0]])

    def read_back(self):
        """True only if the rules are really in the kernel and really hang on the outgoing side."""
        if self.kind == "nft":
            p = self.m.root("nft -j list table inet onionhop_block")
            if p.returncode:
                return False
            items = json.loads(p.stdout)["nftables"]
            hooks = {c["chain"]["name"]: (c["chain"].get("hook"), c["chain"].get("policy")) for c in items if "chain" in c}
            has_gid = str(GID) in p.stdout
            return hooks.get("out") == ("output", "drop") and hooks.get("through") == ("forward", "drop") and has_gid
        for c in ("iptables", "ip6tables"):
            c += self.suffix
            o = self.m.root(f"{c} -S OUTPUT").stdout.splitlines()
            b = self.m.root(f"{c} -S ONIONHOP_BLOCK").stdout
            first = next((l for l in o if l.startswith("-A")), "")
            if first != "-A OUTPUT -j ONIONHOP_BLOCK" or f"--gid-owner {GID}" not in b or "REJECT" not in b.splitlines()[-1]:
                return False
        return True

    def off(self):
        if self.kind == "nft":
            return self.m.release().returncode == 0
        ok = True
        for c in ("iptables", "ip6tables"):
            ok &= self.m.root([c + self.suffix + "-restore", "--noflush", "-w", "5"], inp=ipt_release()).returncode == 0
        return ok


def recover(m, limit, push=None, every=15):
    """Asks for the page again and again, returns the seconds until it came."""
    t = last = time.time()
    tries = 0
    m.pushes = 0
    while time.time() - t < limit:
        if push and time.time() - last > every:
            push()
            m.pushes, last = m.pushes + 1, time.time()
        tries += 1
        good, took, text = page(m, 12)
        if good:
            return round(time.time() - t, 1), tries
        time.sleep(0.5)
    return None, tries


def run(n, kind, fire_kind, stub=False, uid=False, pause=False, home=True):
    """pause: Tor is told to stop the moment the tunnel program dies, and to go on when it is back."""
    g = f"{kind}, {fire_kind}" + (", names by a local service" if stub else "") + (", Tor under its own user number" if uid else "") + ("" if home else ", home network closed")
    m = Machine(n, g, stub=stub)
    try:
        m.up()
        fire = Fire(m, fire_kind, ENGINE_UID if uid else 0, home)
        fire.user_rules()
        before = m.snapshot()
        fast = m.path("marker.jsonl.fast")
        open(fast, "w").close()
        marker = m.bg(["python3", f"{HERE}/marker.py", m.router, m.path("marker.jsonl"), "0.4"], user=True, log="marker.err")
        m.bg(["ping", "-n", "-i", "0.2", MARK4], user=True, log="ping4.log")
        m.bg(["ping", "-n", "-i", "0.2", MARK6], user=True, log="ping6.log")

        def tunnel():
            return m.start_tunnel(singbox(how="uid" if uid else "tcp+udp" if kind == "snowflake" else "tcp", names=bridge_names(kind),
                                          network_dns=m.router if stub else None, home=home, level="info"))
        m.phase("open")
        time.sleep(2.5)
        m.plant()
        m.phase("-")
        t0 = time.time()
        ok, err = fire.on()
        took = time.time() - t0
        m.phase("block, no tunnel")
        row(g, "block loads", "yes", f"yes, in {1000 * took:.0f} ms" if ok else err, ok)
        row(g, "block read back", "in the kernel, on the outgoing side", fire.read_back(), fire.read_back())
        m.plant()
        time.sleep(2)
        m.phase("tunnel starting")
        took = tunnel()
        row(g, "tunnel program starts behind the block", "interface and routes there", f"{took:.1f} s" if took else "no", took)
        gids = re.search(r"^Gid:\s+(.*)$", open(f"/proc/{m.sb_pid}/status").read(), re.M)[1].split()
        row(g, "tunnel program has inherited the group number", f"4 x {GID}", " ".join(gids), set(gids) == {str(GID)})
        row(g, "block read back with tunnel", "true", fire.read_back(), fire.read_back())
        os.remove(fast)
        m.phase("Tor connecting")
        cpu = m.cpu()
        tor = TorRun(m, kind, uid=ENGINE_UID if uid else None)
        time.sleep(2)
        m.plant()
        ok = tor.wait(LIMIT[kind])
        row(g, "Tor reaches 100 % behind the block", f"below {LIMIT[kind]} s",
            f"{tor.percent()} % after {tor.took:.0f} s (tunnel program used {m.cpu() - cpu:.1f} s of the processor)", ok)
        pids = tor.pid()
        m.phase("connected")
        good = False
        if ok:
            for _ in range(3):
                good, took, text = page(m)
                if good:
                    break
            row(g, "a real page through the tunnel as a normal user", "IsTor:true", f"{text} in {took} s", good)
            for tries in (1, 2, 3):
                p = m.user(["curl", "-sSL", "-m", "25", "-o", "/dev/null", "-w", "%{http_code} %{size_download}", "https://www.torproject.org/"], timeout=35)
                if p.stdout.startswith("200"):
                    break
            row(g, "a second page (www.torproject.org), at most 3 tries", "200", f"{p.stdout}, tries: {tries}", p.stdout.startswith("200"))
        p = m.probe("tcp", m.printer, 8080, n=1, data="GET / HTTP/1.0\r\n\r\n")
        row(g, "printer page with block and tunnel", "answer" if home else "refused", p, ("answer" in p) == home)
        if kind == "snowflake":
            socks = [l for l in m.root("ss -Huanp").stdout.splitlines() if "lyrebird" in l]
            def place(a):
                return ("any address" if a.startswith(("0.0.0.0:", "*:", "[::]:")) else "address of the tunnel" if a.startswith(("198.19.255.1:", "[fdfe:"))
                        else "address of the adapter" if a.startswith((m.ip4 + ":", f"[2001:db8:{m.n}:")) else "loopback" if a.startswith(("127.", "[::1]")) else "another address")
            where = collections.Counter(place(l.split()[3]) for l in socks)
            row(g, "UDP sockets the bridge program holds", "written down", f"{len(socks)}: {dict(where)}", True, "fact")
        m.plant()
        time.sleep(1)

        # ---- kill -9, three times: 12 seconds without the tunnel program, at once, a minute
        def without(name, secs):
            m.phase("dying")
            m.kill9()
            m.phase(name)
            t0 = time.time()
            stop()
            open(fast, "w").close()
            rules_left = m.root("ip -4 rule | grep -c -E '^(90[01][0-9]):'; ip -6 rule | grep -c -E '^(90[01][0-9]):'").stdout.split()
            tun_left = "yes" if TUN in m.root("ip -o link").stdout else "no"
            bad, _, text = page(m, 6)
            m.plant()
            time.sleep(max(0, secs - (time.time() - t0)))
            m.plant()
            os.remove(fast)
            row(g, f"page during '{name}'", "nothing", text, not bad)
            row(g, f"left over during '{name}'", "written down", f"interface: {tun_left}, routing rules: {'+'.join(rules_left)}", True, "fact")

        def stop():
            m.said = tor.control("SETCONF DisableNetwork=1") if pause else ""

        def back(case, name):
            m.phase(name)
            took = tunnel()
            if pause:
                case += ", Tor paused at the kill (DisableNetwork 1, later 0)"
                m.said += tor.control("SETCONF DisableNetwork=0")
                if m.said.count("250 OK") < 4:       # login and command, two times
                    case += " " + scrub(m.said)[:80]
            secs, tries = recover(m, 200, tor.nudge if pause else None, 40 if kind == "snowflake" else 15) if ok else (None, 0)
            same = tor.pid() == pids
            m.plant()
            row(g, case, "page again, same Tor", f"tunnel back after {took or -1:.1f} s, page {secs} s later, {tries} tries, same Tor: {same}" + (f", further pushes: {m.pushes}" if pause else ""), secs is not None and same)
        without("dead for 12 s", 12)
        back("Tor recovers after 12 s without tunnel", "started after 12 s")
        m.phase("dying")
        m.kill9()
        stop()
        back("Tor recovers after a kill with a start at once", "started at once")
        without("dead for 60 s", 60)
        back("Tor recovers after 60 s without tunnel", "started after 60 s")
        # ---- the end: Tor off, tunnel off, block stays, then release
        m.phase("ending")
        open(fast, "w").close()
        sh(["pkill", "-TERM", "-f", f"^{TOR} -f {m.dir}/tor/torrc"])
        gone = m.stop_tunnel()
        row(g, "tunnel program ends on SIGTERM", "below 8 s", bool(gone), gone)
        m.phase("tunnel off, block still on")
        m.plant()
        time.sleep(2)
        m.phase("-")
        ok = fire.off()
        m.phase("released")
        time.sleep(2.5)
        m.phase("-")
        sh(["pkill", "-KILL", "-f", f"marker.py {m.router} "])
        after = m.snapshot()
        diff = {k: sorted(set(before[k].splitlines()) ^ set(after[k].splitlines()))[:6] for k in before if before[k] != after[k]}
        row(g, "after the release everything is as before", f"no difference in {len(before)} lists", diff or "no difference", not diff)
        analyse(g, m, uid)
    finally:
        try:
            m.stop_tunnel(signal.SIGKILL, 1)
        except Exception:
            pass
        save_logs(m, g)


OPEN = ("open", "released")


def flags(r):
    if r.proto != 6:
        return PROTO.get(r.proto, "?")
    return "RST" if r.flags & 4 else "FIN" if r.flags & 1 else "SYN" if r.flags & 2 else "ACK or data"


def analyse(g, m, uid):
    time.sleep(0.5)
    recs = m.records()
    table = {}
    dying = collections.Counter()
    leaks = []
    for name, a, b in m.phases:
        if name == "-" or b is None:
            continue
        part = [r for r in recs if a <= r.t < b]
        net = [r for r in part if r.out and classify(r).startswith("internet")]
        marks = [r for r in part if is_marker(r)]
        if name == "dying":
            dying.update(flags(r) for r in net)
            dying["marker"] += len(marks)
            continue
        table[name] = summary(part)
        plants = sum(1 for r in part if r.out and r.dport == PLANT and r.dst == MARK4)
        secs = b - a
        if name in OPEN:
            kinds = {c for c in table[name] if c.startswith(("marker", "dns marker")) and c != f"marker udp {PLANT}"}
            row(g, f"counter test: marker seen while '{name}'", "every kind of sending", f"{len(marks)} packets, {len(kinds)} kinds in {secs:.1f} s",
                len(marks) > 50 and len(kinds) >= 11, "counter")
        else:
            row(g, f"marker outside during '{name}'", "0", f"{len(marks)} in {secs:.1f} s" + (f" {dict(collections.Counter(classify(r) for r in marks))}" if marks else ""), not marks)
            if name not in ("tunnel starting", "ending"):
                row(g, f"counter test: planted packet seen during '{name}'", "more than 0", plants, plants > 0, "counter")
        if name.startswith("dead for") and uid:
            row(g, f"Tor's own packets during '{name}'", "written down", len(net), True, "fact")
        elif name.startswith("dead for") or "block" in name:
            row(g, f"anything at all to the internet during '{name}'", "0", dict(collections.Counter(flags(r) for r in net)) or 0, not net)
    row(g, "packets to the internet between kill -9 and the end of the process (3 kills)", "Tor's own packets go on" if uid else "only the kernel closing connections", dict(+dying) or 0,
        not dying["marker"] and (uid or not dying["udp"] and not dying["SYN"]))
    own = (m.ip4, f"2001:db8:{m.n}:", "fe80:", "::", "0.0.0.0")
    odd = [r for r in recs if r.out and r.kind == "ip" and not (r.src == m.ip4 or r.src == "::" or r.src.startswith(own[1:3]) or r.src == "0.0.0.0")]
    kinds = collections.Counter(f"{flags(r)} from {'tunnel address' if r.src.startswith(('198.19.', 'fdfe:')) else 'foreign address'} to "
                                f"{'tunnel address' if r.dst.startswith(('198.19.', 'fdfe:')) else classify(r)}" for r in odd)
    row(g, "packets outside with a sender address that is not the one of the adapter", "0", dict(kinds) or 0, not odd)
    shut = [(a, b) for name, a, b in m.phases if b and name not in OPEN + ("-",)]
    said = [r for r in recs if r.out and r.kind == "ip" and r.proto in (1, 58) and r.name and any(a <= r.t < b for a, b in shut)]
    row(g, "names of questions inside error messages of the kernel", "0", len(said), not said)
    inv = collections.Counter(classify(r) for name, a, b in m.phases if b and name not in OPEN + ("-",) for r in recs if r.out and a <= r.t < b and classify(r).startswith("invented"))
    row(g, "packets to invented addresses outside", "0", dict(inv) or 0, not inv)
    names = [r.name for r in recs if r.out and r.name]
    row(g, "name of the page asked outside", "never", sum("torproject" in x for x in names), not any("torproject" in x for x in names))
    # what the sending program itself noticed
    notes = [json.loads(l) for l in open(m.path("marker.jsonl"))]
    seen = {}
    for name, a, b in m.phases:
        if name == "-" or b is None:
            continue
        d = collections.defaultdict(collections.Counter)
        slow = collections.defaultdict(list)
        for t, k, r, ms in notes:
            if a <= t < b:
                d[k][r] += 1
                slow[k].append(ms)
        seen[name] = {k: dict(v, median_ms=sorted(slow[k])[len(slow[k]) // 2]) for k, v in d.items()}
    json.dump(dict(outside=table, program=seen), open(f"{OUTDIR}/phases-m{m.n}.json", "w"), indent=1)
    tried = sum(sum(v for x, v in k.items() if x != "median_ms") for n, p in seen.items() if n not in OPEN for k in p.values())
    row(g, "counter test: the second program really sent behind the block", "more than 500 tries", tried, tried > 500, "counter")


def save_logs(m, g):
    try:
        lines = open(m.path("route6.log")).read().splitlines()
        open(f"{OUTDIR}/route6-m{m.n}.txt", "w").write(scrub("\n".join(lines[:60] + ["..."] + lines[-20:])))
    except OSError:
        pass
    try:
        boot = [l for l in open(m.path("tor/log"), errors="replace") if "Bootstrapped" in l or ("[warn]" in l or "[err]" in l) and "giving Tor only" not in l]
        open(f"{OUTDIR}/tor-m{m.n}.txt", "w").write(g + "\n" + scrub("".join(boot))[-9000:])
    except OSError:
        pass
    try:
        text = open(m.path("sing-box.log"), errors="replace").read()
        text = re.sub(r"\x1b\[[0-9;]*m", "", text)
        kinds = collections.Counter()
        for l in text.splitlines():
            l2 = re.sub(r"\[\d+ [\d.]+m?s\]|\[\d+ \d+ms\]", "", l)
            l2 = re.sub(r"^\S+ \S+ \S+ ", "", l2)
            kinds[re.sub(r"#[0-9a-f]{4}|\d+(\.\d+)*", "N", scrub(l2))[:150]] += 1
        with open(f"{OUTDIR}/sing-box-m{m.n}.txt", "w") as f:
            f.write(g + "\n")
            for k, v in kinds.most_common(60):
                f.write(f"{v:6d} {k}\n")
            f.write("\nwarnings and errors, last 25\n")
            f.write("\n".join(scrub(l)[:260] for l in text.splitlines() if re.search(r"ERROR|WARN|FATAL", l))[-6000:])
    except OSError:
        pass


def storm(n, how):
    """A program that opens many connections while Tor is still connecting."""
    g = "busy program while Tor connects (30 new connections or packets in 0.1 s)"
    m = Machine(n, how)
    try:
        m.up()
        m.block(nft_block(engine_uid=ENGINE_UID if how == "uid" else 0))
        m.start_tunnel(singbox(how="uid" if how == "uid" else "tcp", level="info"))
        if how != "quiet":
            open(m.path("marker.jsonl.fast"), "w").close()
            for i in "123":
                m.bg(["python3", f"{HERE}/marker.py", m.router, m.path("marker.jsonl"), "0.1"], user=True, log="marker.err")
        time.sleep(1)
        cpu, t0 = m.cpu(), time.time()
        tor = TorRun(m, "direct", socks=0 if how == "late" else 9050, uid=ENGINE_UID if how == "uid" else None)
        ok = tor.wait(150)
        used = (m.cpu() - cpu) / (time.time() - t0) * 100
        files = max([len(os.listdir(f"/proc/{p}/fd")) for p in tor.pid()] or [0])
        said = tor.open_socks() if how == "late" and ok else ""
        good, took, text = page(m, 30) if ok else (False, 0, "")
        what = {"quiet": "nothing else going on", "early": "Tor's port open from the start", "late": "Tor's port opened only at 100 %",
                "uid": "port open from the start, Tor outside the tunnel by its user number"}[how]
        row(g, what, "written down", f"{tor.percent()} % after {tor.took:.0f} s, tunnel program {used:.0f} % of one processor, Tor has {files} files open, page {text} in {took} s {scrub(said)}",
            ok and good if how != "early" else True, "fact" if how == "early" else "case")
    finally:
        sh(["pkill", "-KILL", "-f", f"marker.py {m.router} "])
        sh(["pkill", "-TERM", "-f", f"^{TOR} -f {m.dir}/"])
        m.stop_tunnel(signal.SIGKILL, 1)
        save_logs(m, how)


def control(n):
    """The same four ways without block and tunnel: does this network allow them at all?"""
    g = "control, no block, no tunnel"
    m = Machine(n, g)
    m.up()
    runs = [TorRun(m, k, 9050 + i, k) for i, k in enumerate(LIMIT)]
    for r in runs:
        ok = r.wait(max(5, LIMIT[r.kind] - (time.time() - r.t0)))
        row(g, f"Tor with {r.kind}", "100 %", f"{r.percent()} % after {r.took:.0f} s", ok, "control")
    sh(["pkill", "-TERM", "-f", f"^{TOR} -f {m.dir}/"])


OUTDIR = "out"
