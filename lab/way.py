"""One way to Tor behind the closed block: block, tunnel program, read back, Tor, page, kill -9, start again, release."""
import collections, json, os, re, signal, time
from lib import *

LIMIT = {"direct": 150, "obfs4": 200, "webtunnel": 200, "snowflake": 300}


class Fire:
    """The kinds of block: nftables, iptables with the nft kernel part, iptables with the old kernel part."""
    def __init__(self, m, kind):
        self.m, self.kind = m, kind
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
            p = self.m.block(nft_block())
            return p.returncode == 0, p.stderr.strip()[:200]
        out = []
        for v6 in (False, True):
            c = ("ip6tables" if v6 else "iptables") + self.suffix + "-restore"
            p = self.m.root([c, "--noflush", "-w", "5"], inp=ipt_block(v6))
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


def recover(m, limit):
    """Asks for the page again and again, returns the seconds until it came."""
    t = time.time()
    tries = 0
    while time.time() - t < limit:
        tries += 1
        good, took, text = page(m, 12)
        if good:
            return round(time.time() - t, 1), tries
        time.sleep(0.5)
    return None, tries


def run(n, kind, fire_kind, stub=False):
    g = f"{kind}, {fire_kind}" + (", names by a local service" if stub else "")
    m = Machine(n, g, stub=stub)
    try:
        m.up()
        fire = Fire(m, fire_kind)
        fire.user_rules()
        before = m.snapshot()
        marker = m.bg(["python3", f"{HERE}/marker.py", m.router, m.path("marker.jsonl")], user=True, log="marker.err")
        m.bg(["ping", "-n", "-i", "0.2", MARK4], user=True, log="ping4.log")
        m.bg(["ping", "-n", "-i", "0.2", MARK6], user=True, log="ping6.log")
        m.phase("open")
        time.sleep(2.5)
        m.plant()
        m.phase("-")
        ok, err = fire.on()
        m.phase("block, no tunnel")
        row(g, "block loads", "yes", "yes" if ok else err, ok)
        row(g, "block read back", "in the kernel, on the outgoing side", fire.read_back(), fire.read_back())
        m.plant()
        time.sleep(2)
        m.phase("tunnel starting")
        took = m.start_tunnel(singbox(network_dns=m.router if stub else None))
        row(g, "tunnel program starts behind the block", "interface and routes there", f"{took:.1f} s" if took else "no", took)
        gids = re.search(r"^Gid:\s+(.*)$", open(f"/proc/{m.sb_pid}/status").read(), re.M)[1].split()
        row(g, "tunnel program has inherited the group number", f"4 x {GID}", " ".join(gids), set(gids) == {str(GID)})
        row(g, "block read back with tunnel", "true", fire.read_back(), fire.read_back())
        m.phase("Tor connecting")
        tor = TorRun(m, kind)
        time.sleep(2)
        m.plant()
        ok = tor.wait(LIMIT[kind])
        row(g, "Tor reaches 100 % behind the block", f"below {LIMIT[kind]} s",
            f"{tor.percent()} % after {tor.took:.0f} s", ok)
        pids = tor.pid()
        m.phase("connected")
        good = False
        if ok:
            for _ in range(3):
                good, took, text = page(m)
                if good:
                    break
            row(g, "a real page through the tunnel as a normal user", "IsTor:true", f"{text} in {took} s", good)
            p = m.user(["curl", "-sSL", "-m", "40", "-o", "/dev/null", "-w", "%{http_code} %{size_download}", "https://www.torproject.org/"], timeout=50)
            row(g, "a second page (www.torproject.org)", "200", p.stdout, p.stdout.startswith("200"))
        m.plant()
        time.sleep(1)
        # ---- kill -9, 12 seconds without the tunnel program
        m.phase("killed, first second")
        t_kill = time.time()
        os.kill(m.sb_pid, signal.SIGKILL)
        wait_for(lambda: not os.path.exists(f"/proc/{m.sb_pid}"), 2, 0.001)
        m.gone = time.time()
        time.sleep(max(0, 1 - (time.time() - t_kill)))
        m.phase("killed, next seconds")
        rules_left = m.root("ip -4 rule | grep -c -E '^(90[01][0-9]):'; ip -6 rule | grep -c -E '^(90[01][0-9]):'").stdout.split()
        tun_left = "yes" if TUN in m.root("ip -o link").stdout else "no"
        bad, took, text = page(m, 6)
        row(g, "page while the tunnel program is dead", "nothing", text, not bad)
        m.plant()
        time.sleep(max(0, 12 - (time.time() - t_kill)))
        row(g, "left over after kill -9", "written down", f"interface: {tun_left}, routing rules: {'+'.join(rules_left)}", True, "fact")
        # ---- start again, block still up, Tor untouched
        m.phase("started again")
        took = m.start_tunnel(singbox(network_dns=m.router if stub else None))
        if ok:
            secs, tries = recover(m, 180)
            row(g, "Tor recovers by itself after 12 s without tunnel", "page again, same Tor", f"{secs} s after the new start, {tries} tries, same process: {tor.pid() == pids}",
                secs is not None and tor.pid() == pids)
            m.plant()
            m.phase("killed again, started at once")
            os.kill(m.sb_pid, signal.SIGKILL)
            took = m.start_tunnel(singbox(network_dns=m.router if stub else None))
            secs, tries = recover(m, 180)
            row(g, "Tor recovers after a kill with a start at once", "page again, same Tor", f"tunnel back after {took:.1f} s, page after {secs} s, {tries} tries",
                secs is not None and tor.pid() == pids)
            m.plant()
            m.phase("killed for 60 s")
            os.kill(m.sb_pid, signal.SIGKILL)
            time.sleep(30)
            m.plant()
            time.sleep(30)
            m.phase("started after 60 s")
            m.start_tunnel(singbox(network_dns=m.router if stub else None))
            secs, tries = recover(m, 240)
            row(g, "Tor recovers by itself after 60 s without tunnel", "page again, same Tor", f"{secs} s after the new start, {tries} tries",
                secs is not None and tor.pid() == pids)
            m.plant()
        # ---- the end: Tor off, tunnel off, block stays, then release
        m.phase("ending")
        tor.p.terminate()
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
        marker.kill()
        sh(["pkill", "-KILL", "-f", f"marker.py {m.router} "])
        after = m.snapshot()
        diff = {k: sorted(set(before[k].splitlines()) ^ set(after[k].splitlines()))[:6] for k in before if before[k] != after[k]}
        row(g, "after the release everything is as before", "no difference in 11 lists", diff or "no difference", not diff)
        analyse(g, m)
    finally:
        try:
            m.stop_tunnel(signal.SIGKILL, 1)
        except Exception:
            pass
        save_logs(m, g)


OPEN = ("open", "released")


def analyse(g, m):
    time.sleep(0.5)
    recs = m.records()
    table = {}
    for name, a, b in m.phases:
        if name == "-" or b is None:
            continue
        part = [r for r in recs if a <= r.t < b]
        table[name] = summary(part)
        marks = sum(1 for r in part if is_marker(r))
        plants = sum(1 for r in part if r.out and r.dport == PLANT and r.dst == MARK4)
        secs = b - a
        if name in OPEN:
            kinds = {c for c in table[name] if c.startswith(("marker", "dns marker"))}
            row(g, f"counter test: marker seen while '{name}'", "every kind of sending", f"{marks} packets, {len(kinds)} kinds in {secs:.1f} s",
                marks > 50 and len(kinds) >= 11, "counter")
        else:
            row(g, f"marker outside during '{name}'", "0", f"{marks} in {secs:.1f} s", marks == 0)
            if name not in ("tunnel starting", "killed, first second", "ending"):
                row(g, f"counter test: planted packet seen during '{name}'", "more than 0", plants, plants > 0, "counter")
        if name.startswith("killed, ") or name in ("block, no tunnel", "tunnel off, block still on", "killed for 60 s"):
            net = [r for r in part if r.out and classify(r).startswith("internet")]
            if name == "killed, first second":
                late = collections.Counter(("FIN or RST" if r.proto == 6 and r.flags & 5 else "ACK or data" if r.proto == 6 else PROTO.get(r.proto, "?"),
                                            f"until {1000 * (max(x.t for x in net) - m.gone):.0f} ms after its end") for r in net if r.t > m.gone)
                early = collections.Counter("FIN or RST" if r.proto == 6 and r.flags & 5 else "ACK or data" if r.proto == 6 else PROTO.get(r.proto, "?") for r in net if r.t <= m.gone)
                row(g, "packets to the internet while the killed program ends and in the second after", "only the kernel closing its connections, nothing after its end",
                    f"until its end ({1000 * (m.gone - a):.0f} ms): {dict(early)}; after: {dict(late)}", not late)
            else:
                row(g, f"anything at all to the internet during '{name}'", "0", len(net), not net)
    own = (m.ip4, f"2001:db8:{m.n}:", "fe80:", "::", "0.0.0.0")
    odd = [r for r in recs if r.out and r.kind == "ip" and not (r.src == m.ip4 or r.src == "::" or r.src.startswith(own[1:3]) or r.src == "0.0.0.0")]
    kinds = collections.Counter(f"{PROTO.get(r.proto)} from {'tunnel address' if r.src.startswith('172.19.') else 'foreign address'} to "
                                f"{'tunnel address' if r.dst.startswith('172.19.') else classify(r)}, flags {r.flags:#x}" for r in odd)
    row(g, "packets outside with a sender address that is not the one of the adapter", "0", dict(kinds) or 0, not odd)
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
        boot = [l for l in open(m.path("tor/log"), errors="replace") if "Bootstrapped" in l or "[warn]" in l or "[err]" in l]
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
