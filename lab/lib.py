"""Helpers of experiment E2: machines made of network namespaces, captures, the block, the tunnel program."""
import collections, hashlib, ipaddress, json, os, re, signal, socket, struct, subprocess, threading, time

GID = 77110            # not in /etc/group; between 65536 and 99999, which systemd lists as unused
MARK = 0x4F48
ENGINE_UID = 77111     # variant: Tor runs under a user number of its own
MARK4, MARK6 = "198.51.100.77", "2001:db8:ffff::77"
W = "/tmp/lab"
SB = "/opt/lab/sing-box"
TOR = "/opt/lab/tor/tor"
LYRE = "/opt/lab/tor/pluggable_transports/lyrebird"
HERE = os.path.dirname(os.path.abspath(__file__))
TUN = "OnionHop"
PLANT = 7999
BEHIND = "10.200.0.53"   # a server at home that is not in the attached network, as in companies

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    raise SystemExit("only on a disposable machine")

START = time.time()
rows, rows_lock = [], threading.Lock()


def say(text):
    print(f"[{time.time() - START:6.1f}] {text}", flush=True)


def row(group, case, expect, seen, ok, kind="case"):
    with rows_lock:
        rows.append(dict(group=group, case=case, expect=expect, seen=str(seen), ok=bool(ok), kind=kind))
    say(f"{'ok  ' if ok else 'FAIL'} [{group}] {case}: {seen}")


def h4(text):
    return hashlib.sha256(text.encode()).hexdigest()[:4]


KEEP_IP = re.compile(r"^(10\.77\.|198\.51\.100\.|172\.1[6-9]\.|172\.2\d\.|127\.|198\.1[89]\.|0\.0\.0\.0|1\.1\.1\.1)")
KEEP_NAME = re.compile(r"(marker\.test|check\.torproject\.org|printer\.lan|page\.test|\.go|\.json|\.lan)$")


def ip6(m):
    try:
        a = ipaddress.ip_address(m[0])
    except ValueError:
        return m[0]
    keep = m[0].startswith(("fdfe:", "fd6f:", "::", "fe80:", "ff0")) or re.match(r"2001:db8:(\d{1,2}|ffff|d):", m[0]) and "::" in m[0]
    return m[0] if keep else "ip6#" + h4(str(a))


def scrub(text):
    """Nothing that points at a bridge may get into an artifact."""
    text = re.sub(r"https?://\S+", lambda m: "url#" + h4(m[0]), text)
    text = re.sub(r"(?<![0-9A-Za-z:.])[0-9a-fA-F]{0,4}(?::[0-9a-fA-F]{0,4}){2,7}(?![0-9A-Za-z:])", ip6, text)
    text = re.sub(r"'[^']{1,40}'", "'..'", text)
    text = re.sub(r"\b\d{1,3}(?:\.\d{1,3}){3}\b", lambda m: m[0] if KEEP_IP.match(m[0]) else "ip#" + h4(m[0]), text)
    text = re.sub(r"\$?\b[0-9A-F]{40}\b(~\w+)?", lambda m: "fp#" + h4(m[0]), text)
    text = re.sub(r"\b[A-Za-z0-9+/]{30,}={0,2}", lambda m: "b64#" + h4(m[0]), text)
    text = re.sub(r"\b(?:[A-Za-z0-9-]+\.)+[A-Za-z]{2,}\b",
                  lambda m: m[0] if KEEP_NAME.search(m[0]) else "name#" + h4(m[0]), text)
    return text


def sh(cmd, timeout=30, inp=None, check=False):
    how = dict(input=inp) if inp is not None else dict(stdin=subprocess.DEVNULL)
    p = subprocess.run(cmd, shell=isinstance(cmd, str), capture_output=True, text=True, timeout=timeout, errors="replace", **how)
    if check and p.returncode:
        raise RuntimeError(f"{cmd if isinstance(cmd, str) else ' '.join(cmd)[:200]}: {p.stderr.strip()[:300]}")
    return p


def wait_for(test, limit, step=0.2):
    t = time.time()
    while time.time() - t < limit:
        v = test()
        if v:
            return v
        time.sleep(step)
    return None


children = []


def bg(cmd, log=None, **kw):
    f = open(log, "ab") if log else subprocess.DEVNULL
    p = subprocess.Popen(cmd, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, start_new_session=True, **kw)
    children.append(p)
    return p


# ---------------------------------------------------------------- packets
Rec = collections.namedtuple("Rec", "t out kind src dst proto sport dport name flags size")


def qname(data):
    try:
        i, parts = 12, []
        while data[i]:
            parts.append(data[i + 1:i + 1 + data[i]].decode("ascii", "replace"))
            i += data[i] + 1
        return ".".join(parts).lower()
    except IndexError:
        return "?"


def read_pcap(path, host_macs):
    out = []
    try:
        data = open(path, "rb").read()
    except FileNotFoundError:
        return out
    if len(data) < 24:
        return out
    e = "<" if data[:4] in (b"\xd4\xc3\xb2\xa1", b"\x4d\x3c\xb2\xa1") else ">"
    nano = data[:4] in (b"\x4d\x3c\xb2\xa1", b"\xa1\xb2\x3c\x4d")
    i = 24
    while i + 16 <= len(data):
        s, us, cl, wl = struct.unpack(e + "IIII", data[i:i + 16])
        f = data[i + 16:i + 16 + cl]
        i += 16 + cl
        if len(f) < 14:
            continue
        t = s + us / (1e9 if nano else 1e6)
        outgoing = f[6:12] not in host_macs
        et = struct.unpack("!H", f[12:14])[0]
        p = f[14:]
        if et == 0x0806:
            out.append(Rec(t, outgoing, "arp", "", "", 0, 0, 0, "", 0, wl)); continue
        if et == 0x0800 and len(p) >= 20:
            ihl = (p[0] & 15) * 4
            proto, src, dst = p[9], socket.inet_ntoa(p[12:16]), socket.inet_ntoa(p[16:20])
            q = p[ihl:]
        elif et == 0x86DD and len(p) >= 40:
            proto, src, dst = p[6], socket.inet_ntop(socket.AF_INET6, p[8:24]), socket.inet_ntop(socket.AF_INET6, p[24:40])
            q = p[40:]
            if proto == 0 and len(q) > 8:       # hop by hop, used by MLD
                proto, q = q[0], q[(q[1] + 1) * 8:]
        else:
            out.append(Rec(t, outgoing, "other", "", "", et, 0, 0, "", 0, wl)); continue
        sp = dp = fl = 0
        name = ""
        if proto in (6, 17) and len(q) >= 4:
            sp, dp = struct.unpack("!HH", q[:4])
            if proto == 6 and len(q) >= 14:
                fl = q[13]
            if proto == 17 and dp == 53:
                name = qname(q[8:])
            if proto == 6 and dp == 53 and len(q) > (q[12] >> 4) * 4 + 14:
                name = qname(q[(q[12] >> 4) * 4 + 2:])
        elif proto in (1, 58) and q:
            dp = q[0]                           # the ICMP type
            inner = q[8:]
            if proto == 1 and dp in (3, 11) and len(inner) > 28 and inner[9] == 17:
                inner = inner[(inner[0] & 15) * 4:]
                if 53 in struct.unpack("!HH", inner[:4]):
                    name = qname(inner[8:])     # an error message carries the question it is about
            elif proto == 58 and dp in (1, 3) and len(inner) > 48 and inner[6] == 17:
                if 53 in struct.unpack("!HH", inner[40:44]):
                    name = qname(inner[48:])
        out.append(Rec(t, outgoing, "ip", src, dst, proto, sp, dp, name, fl, wl))
    return out


PROTO = {1: "icmp", 6: "tcp", 17: "udp", 58: "icmp6", 2: "igmp"}


def classify(r):
    if r.kind != "ip":
        return r.kind
    p = PROTO.get(r.proto, str(r.proto))
    if r.dst in (MARK4, MARK6):
        return f"marker {p} {r.dport}"
    if r.proto == 17 and (r.sport, r.dport) in ((68, 67), (546, 547)):
        return "dhcp"
    if r.proto == 58 and r.dport in (133, 135, 136, 143, 131, 132):
        return "neighbour"
    if r.proto == 2:
        return "igmp"
    if r.dport == 53 and r.proto in (6, 17):
        return "dns marker" if "marker.test" in r.name else "dns"
    if r.dst.startswith(("10.77.", "fe80:", "ff0", "224.", "239.")) or r.dst == "255.255.255.255":
        return f"home {p}"
    if r.dst.startswith(("fd6f:", "fdfe:")):
        return f"invented address {p}"
    if r.dst.startswith("2001:db8:"):
        return f"home {p}"
    return f"internet {p}"


def summary(recs):
    return dict(collections.Counter(classify(r) for r in recs if r.out))


def is_marker(r):
    c = classify(r)
    return r.out and (c == "dns marker" or (c.startswith("marker") and r.dport != PLANT))


# ---------------------------------------------------------------- one machine = one namespace behind its own "home router"
class Machine:
    def __init__(self, n, name, stub=False):
        self.n, self.name, self.stub = n, name, stub
        self.dir = f"{W}/m{n}"
        os.makedirs(self.dir, exist_ok=True)
        os.chmod(self.dir, 0o777)
        self.router, self.printer = f"10.77.{n}.1", f"10.77.{n}.50"
        self.router6 = f"2001:db8:{n}::1"
        self.veth, self.pcap = f"lab{n}", f"{self.dir}/outside.pcap"
        self.phases = []
        self.sb_pid = 0
        self.who = f"labu{n}"       # one user per machine: the tunnel program looks through all programs of a user

    def path(self, name):
        return f"{self.dir}/{name}"

    def up(self):
        n, v = self.n, self.veth
        self.anchor = bg(["unshare", "-n", "-m", "--propagation", "private", "sleep", "100000"])
        me = os.readlink("/proc/self/ns/net")

        def other():
            try:
                return os.readlink(f"/proc/{self.anchor.pid}/ns/net") != me
            except OSError:
                return False
        wait_for(other, 5, 0.05)
        time.sleep(0.1)
        self.pid = self.anchor.pid
        sh(f"ip link add {v} type veth peer name eth0 netns {self.pid}", check=True)
        sh(f"ip addr add {self.router}/24 dev {v}; ip addr add {self.printer}/24 dev {v}; "
           f"ip -6 addr add {self.router6}/64 dev {v} nodad; ip link set {v} up; "
           f"sysctl -qw net.ipv6.conf.{v}.forwarding=1", check=True)     # a router says in its answers that it is one
        self.host_macs = set()
        time.sleep(0.5)
        self.records()
        self.tcpdump = bg(["tcpdump", "-i", v, "-n", "-U", "--immediate-mode", "-s", "220", "-Z", "root", "-w", self.pcap], self.path("tcpdump.log"))
        bg(["dnsmasq", "-k", "--conf-file=/dev/null", "--user=root", f"--interface={v}", "--except-interface=lo",
            "--bind-dynamic", f"--dhcp-range=10.77.{n}.10,10.77.{n}.40,255.255.255.0,2m",
            f"--dhcp-range=2001:db8:{n}::,ra-only", "--enable-ra", f"--ra-param={v},10,1800", f"--dhcp-option=3,{self.router}",
            f"--dhcp-option=6,{self.router}", f"--address=/marker.test/{MARK4}", f"--address=/printer.lan/{self.printer}",
            "--no-hosts", "--dhcp-authoritative", "--log-dhcp", f"--dhcp-leasefile={self.path('leases')}",
            f"--log-facility={self.path('dnsmasq.log')}", f"--pid-file={self.path('dnsmasq.pid')}",
            "--resolv-file=/run/systemd/resolve/resolv.conf"], self.path("dnsmasq.out"))
        self.root("ip link set lo up; ip link set eth0 up")
        # the services of the runner itself (D-Bus, systemd-resolved) must stay out of this
        self.root("mount -t tmpfs none /run/dbus; mount -t tmpfs none /run/systemd/resolve; "
                  f"echo 'nameserver {self.router}' > /run/systemd/resolve/stub-resolv.conf; "
                  "grep -q 10.77 /etc/resolv.conf || mount --bind /run/systemd/resolve/stub-resolv.conf /etc/resolv.conf")
        script = self.path("udhcpc.sh")
        open(script, "w").write("#!/bin/sh\n[ \"$1\" = bound ] || [ \"$1\" = renew ] || exit 0\n"
                                "ip addr replace $ip/24 dev $interface\nip route replace default via $router dev $interface\n"
                                f"echo \"$(date +%s.%N) $1\" >> {self.path('dhcp-events')}\n")
        os.chmod(script, 0o755)
        self.dhcp = self.bg(["udhcpc", "-f", "-i", "eth0", "-s", script, "-t", "20", "-T", "1", "-p", self.path("udhcpc.pid")],
                            log="udhcpc.log")
        ok = wait_for(lambda: "10.77" in self.root("ip -4 -o addr show dev eth0").stdout, 15)
        ok6 = wait_for(lambda: "2001:db8" in self.root("ip -6 -o addr show dev eth0 -tentative scope global").stdout, 10)
        if not ok:
            raise RuntimeError(f"machine {n}: no address by DHCP")
        if not ok6:
            say(f"machine {n}: no IPv6 address")
        self.bg(["stdbuf", "-oL", "ip", "-6", "-ts", "monitor", "route", "address"], log="route6.log")
        ll = re.search(r"inet6 (fe80\S+)/64", sh(f"ip -6 -o addr show dev {v} scope link").stdout)[1]
        self.root(f"ip -6 route add default via {ll} dev eth0 metric 2000")
        self.ip4 = re.search(r"inet (10\.77\.\d+\.\d+)", self.root("ip -4 -o addr show dev eth0").stdout)[1]
        if self.stub:
            # stands for systemd-resolved: programs ask 127.0.0.53, that service asks the DNS address of the tunnel
            self.root("echo 'nameserver 127.0.0.53' > /run/systemd/resolve/stub-resolv.conf")
            self.bg(["dnsmasq", "-k", "--conf-file=/dev/null", "--user=nobody", "--listen-address=127.0.0.53", "--bind-interfaces",
                     "--no-resolv", "--no-hosts", "--cache-size=0", "--server=198.19.255.2", f"--pid-file={self.path('stub.pid')}"],
                    log="stub.log")
        return self

    def enter(self, cmd, user=False, gid=None):
        a = ["nsenter", "-t", str(self.pid), "-n", "-m"]
        if user:
            a += ["setpriv", f"--reuid={self.who}", f"--regid={self.who}", "--init-groups"]
        elif gid is not None:
            a += ["setpriv", f"--regid={gid}", "--clear-groups"]
        return a + (["bash", "-c", cmd] if isinstance(cmd, str) else cmd)

    def root(self, cmd, timeout=30, inp=None, gid=None):
        return sh(self.enter(cmd, gid=gid), timeout=timeout, inp=inp)

    def user(self, cmd, timeout=60):
        return sh(self.enter(cmd, user=True), timeout=timeout)

    def bg(self, cmd, log=None, user=False, gid=None, **kw):
        return bg(self.enter(cmd, user=user, gid=gid), self.path(log) if log else None, **kw)

    # ---- capture
    def records(self, t0=0, t1=1e12):
        # the runner's device manager may give the cable another address after a moment
        self.host_macs.add(bytes.fromhex(open(f"/sys/class/net/{self.veth}/address").read().strip().replace(":", "")))
        return [r for r in read_pcap(self.pcap, self.host_macs) if t0 <= r.t < t1]

    def count(self, t0, test, settle=0.8):
        time.sleep(settle)
        return sum(1 for r in self.records(t0) if r.out and test(r))

    def phase(self, name):
        t = time.time()
        if self.phases:
            self.phases[-1][2] = t
        self.phases.append([name, t, None])
        say(f"m{self.n} {self.name}: {name}")

    # ---- senders
    def probe(self, proto, dst, port, who="user", dev=None, src=None, mark=None, n=3, timeout=2, data="x"):
        """Sends from inside; returns what the program itself noticed."""
        a = ["python3", f"{HERE}/probe.py", proto, dst, str(port), str(n), str(timeout), dev or "-", src or "-", str(mark or 0), data]
        if who == "user":
            p = self.user(a)
        elif who == "root":
            p = self.root(a)
        else:
            p = self.root(a, gid=who)
        return p.stdout.strip() or p.stderr.strip()[-200:]

    def plant(self):
        return self.probe("udp", MARK4, PLANT, who=GID, dev="eth0", n=3)

    # ---- state of the machine
    def snapshot(self):
        cmds = {"nft": "nft -s list ruleset", "iptables": "iptables-save | grep -v '^#' | sed 's/\\[[0-9:]*\\]//'",
                "ip6tables": "ip6tables-save | grep -v '^#' | sed 's/\\[[0-9:]*\\]//'",
                "legacy4": "iptables-legacy-save 2>/dev/null | grep -v '^#' | sed 's/\\[[0-9:]*\\]//'",
                "legacy6": "ip6tables-legacy-save 2>/dev/null | grep -v '^#' | sed 's/\\[[0-9:]*\\]//'",
                "rules4": "ip -4 rule", "rules6": "ip -6 rule",
                "routes4": "ip -4 route show table all | sort",
                "routes6": "ip -6 route show table all | sed 's/ expires [0-9]*sec//' | grep -v '^multicast' | sort",
                "links": "ip -o link | sed 's/^[0-9]*: //; s/ state .*//' | sort", "resolv": "cat /etc/resolv.conf",
                "sysctl": "sysctl -a 2>/dev/null | grep -E '^net\\.(ipv4|ipv6|netfilter|bridge)' | "
                          "grep -vE 'nf_conntrack_count|nf_log|neigh|stable_secret|route.*(gc|flush)|cookie|fib_sync|inet_peer|icmp_msgs' | sort"}
        return {k: self.root(c).stdout for k, c in cmds.items()}

    # ---- block
    def block(self, text):
        return self.root(["nft", "-f", "-"], inp=text)

    def release(self):
        return self.root("nft delete table inet onionhop_block")

    # ---- tunnel program
    def start_tunnel(self, config, gid=GID, log="sing-box.log"):
        """Like the helper: a parent that has taken the group number starts the tunnel program, which inherits it."""
        path = self.path("sing-box.json")
        json.dump(config, open(path, "w"), indent=1)
        c = self.root([SB, "check", "-c", path])
        if c.returncode:
            raise RuntimeError("config refused: " + scrub(c.stderr)[-400:])
        t = time.time()
        pidfile = self.path("sing-box.pid")
        if os.path.exists(pidfile):
            os.remove(pidfile)
        self.helper = self.bg(f"{SB} run -c {path} >> {self.path(log)} 2>&1 & echo $! > {pidfile}; wait", gid=gid)
        wait_for(lambda: os.path.exists(pidfile) and open(pidfile).read().strip(), 5, 0.02)
        self.sb_pid = int(open(pidfile).read())
        up = wait_for(lambda: "2022" in self.root("ip -4 rule").stdout and "UP" in self.root(f"ip -o link show {TUN}").stdout, 15, 0.05)
        return (time.time() - t) if up else None

    def kill9(self):
        """Kills the tunnel program and returns the moment at which it was really gone."""
        os.kill(self.sb_pid, signal.SIGKILL)
        wait_for(lambda: not os.path.exists(f"/proc/{self.sb_pid}"), 3, 0.001)
        return time.time()

    def cpu(self):
        try:
            f = open(f"/proc/{self.sb_pid}/stat").read().rsplit(")", 1)[1].split()
            return (int(f[11]) + int(f[12])) / os.sysconf("SC_CLK_TCK")
        except OSError:
            return 0

    def stop_tunnel(self, sig=signal.SIGTERM, wait=8):
        try:
            os.kill(self.sb_pid, sig)
        except ProcessLookupError:
            return True
        return wait_for(lambda: not os.path.exists(f"/proc/{self.sb_pid}"), wait, 0.02)

# ---------------------------------------------------------------- the block, as the helper would write it
HOME4 = "10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16, 224.0.0.0/24, 239.255.0.0/16, 255.255.255.255"
HOME6 = "fc00::/7, fe80::/10, ff02::/16, ff05::/16"
FAKE6 = "fd6f:6e69:6f6e::/48"        # all ranges of invented IPv6 addresses (E1); lies inside fc00::/7
TUN4, TUN6 = "198.19.255.0/30", "fdfe:dcba:9876::/126"


def nft_block(home=True, dhcp=True, nd=True, lo=True, dns=True, through=True, established=False, refuse=True,
              priority=100, allow="gid", flags="", delete_first=True, more_home6="", tun4=TUN4, engine_uid=0, late=True, fake=True):
    t = "inet onionhop_block"
    s = []
    if delete_first:
        s += [f"table {t}", f"delete table {t}"]
    s += [f"table {t} {{"]
    if flags:
        s += [f"  flags {flags}"]
    s += [f"  set home4 {{ type ipv4_addr; flags interval; elements = {{ {HOME4} }}; }}",
          f"  set home6 {{ type ipv6_addr; flags interval; elements = {{ {HOME6}{more_home6} }}; }}",
          "  chain refuse {"]
    if refuse:
        s += ["    meta l4proto tcp counter reject with tcp reset", "    counter reject with icmpx admin-prohibited"]
    else:
        s += ["    counter drop"]
    s += ["  }", "  chain out {", f"    type filter hook output priority {priority}; policy drop;"]
    if lo:
        s += ['    oifname "lo" counter accept']
    if established:
        s += ["    ct state established,related counter accept"]
    s += [f'    oifname "{TUN}" counter accept']
    if tun4:        # answers and leftovers with the address of the tunnel have no business on the real adapter
        s += [f"    ip saddr {tun4} counter drop", f"    ip6 saddr {TUN6} counter drop"]
    if allow == "gid":
        s += [f"    meta skgid {GID} counter accept"]
    elif allow == "mark":
        s += [f"    meta mark {MARK:#x} counter accept"]
    elif allow == "gid+ct":
        s += [f"    meta skgid {GID} ct mark set {MARK:#x} counter accept", f"    ct mark {MARK:#x} counter accept"]
    if engine_uid:
        s += [f"    meta skuid {engine_uid} counter accept"]
    if dhcp:
        s += ["    udp sport 68 udp dport 67 counter accept", "    udp sport 546 udp dport 547 counter accept"]
    if nd:
        s += ["    icmpv6 type { nd-router-solicit, nd-neighbor-solicit, nd-neighbor-advert, mld2-listener-report } counter accept"]
    if late:        # "nobody listens here" for a late answer carries the name that was asked
        s += ["    icmp type destination-unreachable icmp code port-unreachable counter drop",
              "    icmpv6 type destination-unreachable icmpv6 code port-unreachable counter drop"]
    if home:
        if dns:
            s += ["    meta l4proto { tcp, udp } th dport { 53, 853 } jump refuse"]
        if fake:        # invented addresses that a program still remembers are not the home network
            s += [f"    ip6 daddr {{ {FAKE6}, {TUN6} }} counter jump refuse"]
        s += ["    ip daddr @home4 counter accept", "    ip6 daddr @home6 counter accept"]
    s += ["    jump refuse", "  }"]
    if through:
        s += ["  chain through {", f"    type filter hook forward priority {priority}; policy drop;",
              f'    oifname "{TUN}" counter accept', f'    iifname "{TUN}" counter accept']
        if late:
            s += ["    icmp type destination-unreachable icmp code port-unreachable counter drop",
              "    icmpv6 type destination-unreachable icmpv6 code port-unreachable counter drop"]
        if home:
            s += ["    meta l4proto { tcp, udp } th dport { 53, 853 } jump refuse",
                  f"    ip6 daddr {{ {FAKE6}, {TUN6} }} counter jump refuse",
                  "    ip daddr @home4 counter accept", "    ip6 daddr @home6 counter accept"]
        s += ["    jump refuse", "  }"]
    s += ["}", ""]
    return "\n".join(s)


def ipt_block(v6=False, home=True, ok="RETURN", through=True, tun4=TUN4):
    """For iptables-restore --noflush: one step per family. RETURN and not ACCEPT, so later rules of others still count."""
    c, f = "ONIONHOP_BLOCK", "ONIONHOP_FWD"
    adm = "icmp6-adm-prohibited" if v6 else "icmp-admin-prohibited"
    s = ["*filter", f":{c} - [0:0]"] + ([f":{f} - [0:0]"] if through else [])
    s += [f"-A {c} -o lo -j {ok}", f"-A {c} -o {TUN} -j {ok}", f"-A {c} -s {TUN6 if v6 else tun4} -j DROP",
          f"-A {c} -m owner --gid-owner {GID} -j {ok}"]
    if v6:
        s += [f"-A {c} -p udp -m udp --sport 546 --dport 547 -j {ok}"]
        s += [f"-A {c} -p ipv6-icmp -m icmp6 --icmpv6-type {t} -j {ok}" for t in (133, 135, 136, 143)]
    else:
        s += [f"-A {c} -p udp -m udp --sport 68 --dport 67 -j {ok}"]
    if through:
        s += [f"-A {f} -o {TUN} -j {ok}", f"-A {f} -i {TUN} -j {ok}"]
    nets = (HOME6 if v6 else HOME4).split(", ")
    for chain in [c] + ([f] if through else []):
        s += [f"-A {chain} -p ipv6-icmp -m icmp6 --icmpv6-type port-unreachable -j DROP" if v6 else
              f"-A {chain} -p icmp -m icmp --icmp-type port-unreachable -j DROP"]
        if home:
            for p in ("tcp", "udp"):
                s += [f"-A {chain} -p {p} -m multiport --dports 53,853 -j REJECT --reject-with {'tcp-reset' if p == 'tcp' else adm}"]
            if v6:
                s += [f"-A {chain} -d {n} -p tcp -j REJECT --reject-with tcp-reset" for n in (FAKE6, TUN6)]
                s += [f"-A {chain} -d {n} -j REJECT --reject-with {adm}" for n in (FAKE6, TUN6)]
            s += [f"-A {chain} -d {n} -j {ok}" for n in nets]
        s += [f"-A {chain} -p tcp -j REJECT --reject-with tcp-reset", f"-A {chain} -j REJECT --reject-with {adm}"]
    s += [f"-I OUTPUT 1 -j {c}"] + ([f"-I FORWARD 1 -j {f}"] if through else []) + ["COMMIT", ""]
    return "\n".join(s)


def ipt_release():
    return "\n".join(["*filter", "-D OUTPUT -j ONIONHOP_BLOCK", "-D FORWARD -j ONIONHOP_FWD", "-F ONIONHOP_BLOCK", "-F ONIONHOP_FWD",
                      "-X ONIONHOP_BLOCK", "-X ONIONHOP_FWD", "COMMIT", ""])


# ---------------------------------------------------------------- the config of the tunnel program
def singbox(engine=(TOR, LYRE), how="tcp", names=(), socks=9050, network_dns=None, home=True, direct=(), mark=None, strict=True,
            v6=True, address="198.19.255.1/30", level="debug", dot=True):
    """how: 'plan'    as in the plan: everything of Tor's programs goes out, their questions too
            'tcp'     only their TCP goes out; names only by the list of names in the bridge lines (direct, obfs4, WebTunnel)
            'tcp+udp' the same plus UDP of the bridge program to ports from 1024 on (Snowflake)
            'uid'     Tor has a user number of its own, the kernel keeps it out of the tunnel"""
    network = {"type": "local", "tag": "network"} if network_dns is None else \
              {"type": "udp", "tag": "network", "server": network_dns}
    engine = list(engine)
    hijack = {"port": 53, "action": "hijack-dns"}
    if how == "plan":
        rules = [{"process_path": engine, "outbound": "direct"}, hijack]
        dns_rules = [{"process_path": engine + list(direct), "server": "network"}]
    else:
        rules = [hijack, {"ip_cidr": ["198.18.0.0/15", FAKE6], "action": "reject", "no_drop": True}]
        if how != "uid":
            rules += [{"process_path": engine, "network": "tcp", "outbound": "direct"}]
        if how == "tcp+udp":
            rules += [{"process_path": [LYRE] if LYRE in engine else engine, "network": "udp", "port_range": ["1024:65535"], "outbound": "direct"}]
        dns_rules = [{"domain": list(names), "server": "network"}] if names else []
    if home:
        if dot:         # port 853 (DNS over TLS) at home: the block closes it only for what does not go through the tunnel program
            rules += [{"ip_is_private": True, "port": 853, "action": "reject", "no_drop": True}]
        rules += [{"ip_is_private": True, "outbound": "direct"}]
    if direct:
        rules += [{"process_path": list(direct), "outbound": "direct"}]
    rules += [{"network": ["udp", "icmp"], "action": "reject", "no_drop": True}]
    route = {"auto_detect_interface": True, "default_domain_resolver": "network", "rules": rules, "final": "tor"}
    if mark:
        route["default_mark"] = mark
    # from here on as E1 recommends it for a plan without country rules
    home_name = r"^(_[^.]+\.)*([^_.][^.]*\.)?(_[^.]+\.)*"
    private = [f"{i}.172.in-addr.arpa" for i in range(16, 32)] + ["10.in-addr.arpa", "168.192.in-addr.arpa", "254.169.in-addr.arpa"]
    dns_rules += [{"domain_regex": ["^[^.]+$"] + [home_name + x + "$" for x in ("local", "lan", r"home\.arpa")], "server": "network"},
                  {"domain_suffix": [".local", ".lan", ".home.arpa"], "action": "predefined", "rcode": "NXDOMAIN"},
                  {"domain_suffix": ["." + x for x in private], "server": "network"},
                  {"domain_suffix": [".onion"], "query_type": ["A", "AAAA"], "server": "fake", "rewrite_ttl": 5},
                  {"domain_suffix": [".onion"], "action": "predefined", "rcode": "NXDOMAIN"},
                  {"query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR"},
                  {"query_type": ["A", "AAAA"], "server": "fake", "rewrite_ttl": 5}]
    tun = {"type": "tun", "tag": "tun-in", "interface_name": TUN,
           "address": [address] + (["fdfe:dcba:9876::1/126"] if v6 else []),
           "auto_route": True, "strict_route": strict, "stack": "gvisor"}
    if how == "uid":
        tun["exclude_uid"] = [ENGINE_UID]
    return {
        "log": {"level": level, "timestamp": True},
        "dns": {"servers": [network,
                            {"type": "fakeip", "tag": "fake", "inet4_range": "198.18.0.0/18", "inet6_range": "fd6f:6e69:6f6e:0::/64"},
                            {"type": "tcp", "tag": "through-tor", "server": "1.1.1.1", "detour": "tor-names"}],
                "rules": dns_rules, "final": "through-tor"},
        "inbounds": [tun],
        "outbounds": [{"type": "socks", "tag": "tor", "server": "127.0.0.1", "server_port": socks, "version": "5"},
                      {"type": "socks", "tag": "tor-names", "server": "127.0.0.1", "server_port": socks, "version": "5", "username": "names", "password": "0"},
                      {"type": "direct", "tag": "direct"}],
        "route": route}


# ---------------------------------------------------------------- Tor
def bridges(kind, count=12):
    def lines(f):
        return [l.strip() for l in open(f"/opt/lab/bridges/{f}.txt") if l.startswith(kind + " ")]
    if kind == "snowflake":
        return lines("builtin")[:2]
    if kind == "obfs4":
        return (lines("builtin") + lines("obfs4"))[:count]
    return lines("webtunnel")[:count]


def bridge_names(kind):
    """The host names that the chosen bridge lines need. Only these are ever asked at the DNS server of the network."""
    out = set()
    for line in bridges(kind) if kind != "direct" else []:
        for v in re.findall(r"\b(?:url|fronts?|ice|ampcache|sqsqueue)=(\S+)", line):
            for one in v.split(","):
                host = re.sub(r"^(?:https?://|stuns?:|turns?:)", "", one).split("/")[0].split(":")[0]
                if re.search(r"[a-zA-Z]", host) and "." in host:
                    out.add(host.lower())
    return sorted(out)


class TorRun:
    def __init__(self, m, kind, socks=9050, tag="tor", uid=None):
        self.m, self.kind = m, kind
        d = m.path(tag)
        os.makedirs(d, exist_ok=True)
        owner = str(uid or m.who)
        sh(["chown", owner, d]); os.chmod(d, 0o700)
        rc = ["ControlPort 127.0.0.1:9051"] if tag == "tor" else []
        rc += [f"DataDirectory {d}/data", f"SocksPort 127.0.0.1:{socks}" if socks else "SocksPort 0", f"Log notice file {d}/log", "ClientOnly 1",
              "AvoidDiskWrites 1"]
        if kind != "direct":
            rc += ["UseBridges 1", f"ClientTransportPlugin obfs4,webtunnel,snowflake exec {LYRE}"]
            rc += ["Bridge " + b for b in bridges(kind)]
        self.log = f"{d}/log"
        open(f"{d}/torrc", "w").write("\n".join(rc) + "\n")
        sh(["chown", owner, f"{d}/torrc"])
        self.t0 = time.time()
        cmd = ["env", "LD_LIBRARY_PATH=/opt/lab/tor", TOR, "-f", f"{d}/torrc"]
        if uid:
            cmd = ["setpriv", f"--reuid={uid}", f"--regid={uid}", "--clear-groups"] + cmd
        self.p = m.bg(cmd, log=f"{tag}.out", user=not uid)

    def control(self, *lines):
        text = "\r\n".join(("AUTHENTICATE",) + lines + ("QUIT", ""))
        return self.m.root(["python3", "-c", "import socket,sys\ns=socket.create_connection(('127.0.0.1',9051),5)\ns.sendall(sys.argv[1].encode())\n"
                            "s.settimeout(3)\nd=b''\nwhile True:\n x=s.recv(999)\n if not x: break\n d+=x\nprint(d.decode().replace(chr(13)+chr(10),' / '))", text]).stdout.strip()

    def open_socks(self, port=9050):
        """Opens the door for programs only now."""
        return self.control(f'SETCONF SocksPort="127.0.0.1:{port}"')

    def nudge(self):
        """Tells Tor to close all connections and to begin again."""
        a = self.control("SETCONF DisableNetwork=1")
        time.sleep(0.5)
        return a + self.control("SETCONF DisableNetwork=0")

    def percent(self):
        try:
            n = re.findall(r"Bootstrapped (\d+)%", open(self.log, errors="replace").read())
            return int(n[-1]) if n else 0
        except FileNotFoundError:
            return 0

    def wait(self, limit):
        ok = wait_for(lambda: self.percent() == 100 or self.p.poll() is not None, limit, 0.3)
        self.took = time.time() - self.t0
        return bool(ok) and self.percent() == 100

    def pid(self):
        return sh(["pgrep", "-f", f"^{TOR} -f {os.path.dirname(self.log)}/torrc"]).stdout.split()


def page(m, limit=25):
    """One real page as the normal user, without any proxy setting."""
    t = time.time()
    p = m.user(["curl", "-sS", "-m", str(limit), "-w", "\n%{http_code}", "https://check.torproject.org/api/ip"], timeout=limit + 10)
    good = '"IsTor":true' in p.stdout
    return good, round(time.time() - t, 1), ("IsTor:true" if good else scrub((p.stdout + p.stderr).strip())[-120:])
