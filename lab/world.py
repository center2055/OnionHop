"""A small world of its own: a computer, a home network and an internet, each in its own network namespace."""
import ipaddress
import json
import os
import re
import signal
import struct
import subprocess
import threading
import time

import plan

OPT = "/opt/lab"
OUT = os.environ["LAB_OUT"]
PROGRAMS = {
    "tor": "/opt/apps/torapp", "direct": "/opt/apps/directapp", "blocked": "/opt/apps/blockedapp", "other": "/opt/apps/otherapp",
    "named": "/opt/apps/Named App/namedapp", "bridge": "/opt/onionhop/tor/pluggable_transports/bridgeprog",
}
FAKES = [ipaddress.ip_network(plan.FAKE4_ALL), ipaddress.ip_network(plan.FAKE6_ALL)]


def is_fake(address):
    address = ipaddress.ip_address(address.split("%")[0])
    return any(address.version == net.version and address in net for net in FAKES)


def packets(path):
    """(destination, protocol, destination port, raw) of every packet in a capture"""
    try:
        data = open(path, "rb").read()
    except OSError:
        return
    pos = 24
    while pos + 16 <= len(data):
        size = struct.unpack("<I", data[pos + 8:pos + 12])[0]
        raw = data[pos + 16:pos + 16 + size]
        pos += 16 + size
        kind = raw[12:14]
        if kind == b"\x08\x00" and len(raw) >= 34:
            head = (raw[14] & 15) * 4
            proto, dst, rest = raw[23], str(ipaddress.ip_address(raw[30:34])), raw[14 + head:]
        elif kind == b"\x86\xdd" and len(raw) >= 54:
            proto, dst, rest = raw[20], str(ipaddress.ip_address(raw[38:54])), raw[54:]
        else:
            continue
        port = struct.unpack("!H", rest[2:4])[0] if proto in (6, 17) and len(rest) >= 4 else 0
        yield dst, proto, port, raw


class World:
    def __init__(self, name, resolver="plain", net_ipv6=True, kernel_ipv6=True, real=False, env=None):
        self.name, self.resolver, self.net_ipv6, self.kernel_ipv6, self.real = name, resolver, net_ipv6, kernel_ipv6, real
        self.dir, self.out = f"{OPT}/w/{name}", f"{OUT}/{name}"
        self.children, self.cases, self.box, self.number, self.runs = [], [], None, 0, 0
        self.notes = []
        self.env = {**os.environ, "PYTHONDONTWRITEBYTECODE": "1", **(env or {})}
        os.makedirs(self.dir + "/up", exist_ok=True)
        os.makedirs(self.dir + "/work", exist_ok=True)
        os.makedirs(self.dir + "/box", exist_ok=True)
        os.makedirs(self.out, exist_ok=True)
        self.home_log, self.inet_log, self.tor_log = (f"{self.out}/{n}.jsonl" for n in ("home", "inet", "tor"))
        self.pcap = f"{self.dir}/wire.pcap"

    # --- building ---
    def sh(self, text, check=True):
        done = subprocess.run(["bash", "-c", text], capture_output=True, text=True, timeout=60)
        if check and done.returncode:
            raise RuntimeError(f"{text}: {done.stderr.strip()[:300]}")
        return done.stdout

    def ns(self, which, text, check=True):
        return self.sh(f"ip netns exec {self.name}-{which} bash -c '{text}'", check)

    def background(self, command, log=None):
        child = subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=open(log, "a") if log else subprocess.DEVNULL, stderr=subprocess.STDOUT, env=self.env)
        self.children.append(child)
        return child

    def build(self):
        n = self.name
        for part in ("pc", "home", "inet"):
            self.sh(f"ip netns add {n}-{part}")
            self.ns(part, "sysctl -qw net.ipv6.conf.all.accept_dad=0 net.ipv6.conf.default.accept_dad=0 net.ipv4.conf.all.rp_filter=0 net.ipv4.conf.default.rp_filter=0; ip link set lo up")
        if not self.kernel_ipv6:
            self.ns("pc", "sysctl -qw net.ipv6.conf.all.disable_ipv6=1 net.ipv6.conf.default.disable_ipv6=1")
        self.sh(f"ip link add eth0 netns {n}-pc type veth peer name lan0 netns {n}-home")
        self.ns("home", "ip link set lan0 up; for a in 192.168.77.1/24 192.168.77.2/24 192.168.77.50/24 192.168.88.1/24; do ip addr add $a dev lan0; done; ip addr add 10.9.0.5/32 dev lo; sysctl -qw net.ipv4.ip_forward=1 net.ipv6.conf.all.forwarding=1")
        self.ns("home", "ip addr add fd77::1/64 dev lan0 nodad; ip addr add fe80::1/64 dev lan0 nodad")
        self.ns("pc", "ip link set eth0 up; ip addr add 192.168.77.10/24 dev eth0; ip route add default via 192.168.77.1; sysctl -qw net.ipv4.ping_group_range=\"0 2147483647\"")
        if self.kernel_ipv6 and self.net_ipv6:
            self.ns("pc", "ip addr add fd77::10/64 dev eth0 nodad; ip -6 route add default via fd77::1 dev eth0")
        if self.real:
            self.sh(f"ip link add lab-real type veth peer name wan0 netns {n}-home && ip addr add 10.255.0.2/30 dev lab-real && ip link set lab-real up")
            self.sh("sysctl -qw net.ipv4.ip_forward=1; ip route add 192.168.77.0/24 via 10.255.0.1; "
                    "iptables -t nat -A POSTROUTING -s 192.168.77.0/24 -j MASQUERADE; iptables -t nat -A POSTROUTING -s 10.255.0.0/30 -j MASQUERADE; "
                    "iptables -I FORWARD -i lab-real -j ACCEPT; iptables -I FORWARD -o lab-real -j ACCEPT")
            self.ns("home", "ip link set wan0 up; ip addr add 10.255.0.1/30 dev wan0; ip route add default via 10.255.0.2")
        else:
            self.sh(f"ip link add wan0 netns {n}-home type veth peer name net0 netns {n}-inet")
            self.ns("home", "ip link set wan0 up; ip addr add 10.255.0.1/30 dev wan0; ip route add default via 10.255.0.2; ip addr add fd99::1/64 dev wan0 nodad; ip -6 route add default via fd99::2 dev wan0")
            self.ns("inet", "ip link set net0 up; ip addr add 10.255.0.2/30 dev net0; ip addr add fd99::2/64 dev net0 nodad; ip route add 192.168.0.0/16 via 10.255.0.1; ip -6 route add fd77::/64 via fd99::1 dev net0; ip route add blackhole 198.18.0.0/15; "
                    "for a in 192.0.2.0/24 203.0.112.0/23 198.51.100.0/24 45.10.0.0/16 8.8.8.8/32 9.9.9.9/32 " + self.env.get("LAB_REAL_COUNTRY_NET", "1.2.3.") + "0/24; do ip route add local $a dev lo; done; "
                    "for a in 2001:db8::/32 2001:4860:4860::8888/128; do ip -6 route add local $a dev lo; done")
            self.background(["ip", "netns", "exec", f"{n}-inet", "python3", f"{OPT}/server.py", "inet", self.inet_log], f"{self.out}/errors.txt")
        self.background(["ip", "netns", "exec", f"{n}-home", "python3", f"{OPT}/server.py", "home", self.home_log] + (["forward"] if self.real else []), f"{self.out}/errors.txt")
        self.holder = self.background(["ip", "netns", "exec", f"{n}-pc", "unshare", "-m", "--propagation", "private", "sleep", "100000"])
        for _ in range(100):
            if open(f"/proc/{self.holder.pid}/comm").read().strip() == "sleep":
                break
            time.sleep(0.05)
        self.inner(f"mount -t tmpfs tmpfs /run; mkdir -p /run/lock; mount -t overlay overlay -o lowerdir=/etc,upperdir={self.dir}/up,workdir={self.dir}/work /etc; rm -f /etc/resolv.conf")
        if self.resolver == "resolved":
            self.start_resolved()
        else:
            self.resolv_conf("192.168.77.1")
        self.background(["ip", "netns", "exec", f"{n}-pc", "tcpdump", "-i", "eth0", "-n", "-U", "--immediate-mode", "-s", "0", "-w", self.pcap], f"{self.out}/tcpdump.txt")
        if not self.real:
            self.start_tor()
        time.sleep(1)

    def enter(self):
        return ["nsenter", "-t", str(self.holder.pid), "-m", "-n", "--"]

    def inner(self, text, check=True):
        done = subprocess.run(self.enter() + ["bash", "-c", text], capture_output=True, text=True, timeout=60, env=self.env)
        if check and done.returncode:
            raise RuntimeError(f"{text}: {done.stderr.strip()[:300]}")
        return done.stdout + (done.stderr if not check else "")

    def resolv_conf(self, server, how="rename", search="corp.internal"):
        text = f"search {search}\nnameserver {server}\n"
        if how == "rename":
            self.inner(f"printf %s '{text}' > /etc/resolv.conf.new && mv /etc/resolv.conf.new /etc/resolv.conf")
        else:
            self.inner(f"printf %s '{text}' > /etc/resolv.conf")

    def start_resolved(self):
        self.inner("mkdir -p /run/dbus /run/systemd/resolve /etc/systemd/resolved.conf.d; chown systemd-resolve:systemd-resolve /run/systemd/resolve; "
                   "printf '[Resolve]\\nFallbackDNS=\\n' > /etc/systemd/resolved.conf.d/lab.conf; ln -s /run/systemd/resolve/stub-resolv.conf /etc/resolv.conf")
        self.background(self.enter() + ["dbus-daemon", "--system", "--nofork", "--nopidfile"], f"{self.out}/dbus.txt")
        for _ in range(100):
            if "yes" in self.inner("test -S /run/dbus/system_bus_socket && echo yes", False):
                break
            time.sleep(0.05)
        self.background(self.enter() + ["/usr/lib/systemd/systemd-resolved"], f"{self.out}/resolved.txt")
        for _ in range(100):
            if self.inner("resolvectl status eth0 >/dev/null 2>&1 && echo yes", False).strip() == "yes":
                break
            time.sleep(0.1)
        self.inner("resolvectl dns eth0 192.168.77.1; resolvectl domain eth0 corp.internal")

    def start_tor(self):
        self.faketor = self.background(self.enter() + ["env", "PYTHONHOME=/usr", plan.ENGINE[0], f"{OPT}/server.py", "tor", self.tor_log, "19050"], f"{self.out}/errors.txt")

    # --- the tunnel program ---
    def start(self, tag, wait=1.2, environment=None, **options):
        """Starts sing-box. Returns the seconds until it says that it runs, or None."""
        config = plan.build(options)
        path = f"{self.out}/{tag}.json"
        with open(path, "w") as file:
            json.dump(config, file, indent=1)
        self.tag, self.options, self.box_log = tag, options, f"{self.dir}/{tag}.log" if self.real else f"{self.out}/{tag}.log"
        begin = time.time()
        self.box_begin = begin
        self.box = subprocess.Popen(self.enter() + ["env"] + (environment or []) + ["/opt/onionhop/core/sing-box", "run", "--disable-color", "-D", f"{self.dir}/box", "-c", path],
                                    stdin=subprocess.DEVNULL, stdout=open(self.box_log, "w"), stderr=subprocess.STDOUT)
        self.children.append(self.box)
        while time.time() - begin < 15:
            text = open(self.box_log).read()
            if "sing-box started" in text:
                self.box_ready = time.time()
                time.sleep(wait)
                return round(self.box_ready - begin, 2)
            if self.box.poll() is not None:
                break
            time.sleep(0.02)
        self.notes.append(f"{tag}: sing-box did not start: " + " | ".join(self.box_errors()[-2:]))
        return None

    def box_errors(self):
        return [line[-260:] for line in open(self.box_log).read().splitlines() if "FATAL" in line or "ERROR" in line]

    def stop(self, how=signal.SIGTERM):
        begin = time.time()
        if self.box and self.box.poll() is None:
            self.box.send_signal(how)
            try:
                self.box.wait(12)
            except subprocess.TimeoutExpired:
                self.notes.append(f"{self.tag}: did not end within 12 seconds")
                self.box.kill()
                self.box.wait()
        self.stopped = time.time()
        return round(self.stopped - begin, 2)

    def close(self):
        self.stop()
        for child in reversed(self.children):
            if child.poll() is None:
                child.terminate()
        time.sleep(0.3)
        for child in self.children:
            if child.poll() is None:
                child.kill()

    # --- programs ---
    container = ""  # the network namespace of a container, when a program shall run in one

    def command(self, program, op, args, more=None, **extra):
        call = {"op": op, "args": list(args), "more": more or {}, **extra}
        if self.container:
            return ["ip", "netns", "exec", self.container, "env", "PYTHONHOME=/usr", f"PYTHONPATH={OPT}", PROGRAMS[program], f"{OPT}/probe.py", json.dumps(call)]
        return self.enter() + ["setpriv", "--reuid=65534", "--regid=65534", "--clear-groups", "env", "PYTHONHOME=/usr", f"PYTHONPATH={OPT}",
                               PROGRAMS[program], f"{OPT}/probe.py", json.dumps(call)]

    def probe(self, program, op, *args, more=None, limit=60, **extra):
        try:
            done = subprocess.run(self.command(program, op, args, more, **extra), capture_output=True, text=True, timeout=limit, env=self.env)
            return json.loads(done.stdout)
        except (subprocess.TimeoutExpired, ValueError) as ex:
            text = done.stderr.strip()[-200:] if isinstance(ex, ValueError) else "no answer within the limit"
            return {"way": "", "err": "PROBE:" + text, "addrs": []}

    def later(self, program, op, *args, more=None, **extra):
        """The same in the background. The result comes from the returned function."""
        child = subprocess.Popen(self.command(program, op, args, more, **extra), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, env=self.env)
        return lambda: json.loads(child.communicate(timeout=100)[0] or "{}")

    def token(self, letter="q"):
        self.number += 1
        return f"q{self.name}{self.number:03d}{letter}z"

    # --- cases ---
    def case(self, title, program, op, name="{}.web.example", args=(), expect=None, counter=False, more=None, group="", letter="q", **extra):
        token = self.token(letter)
        name = name.replace("{}", token)
        got = self.probe(program, op, name, *[a.replace("{}", token) if isinstance(a, str) else a for a in args], more=more, **extra)
        return self.keep(title, program, got, self.first(program, op, name, args, expect or {}), token, counter, group, name)

    asks_first = False  # with a country rule and Tor ready, the A question of every name that no rule by name decides goes through Tor first

    def first(self, program, op, name, args, expect):
        kind = name.split(".")[-2] if name.endswith(".example") and name.count(".") >= 2 else ""
        if not self.asks_first or expect.get("tordns") is not False or kind not in ("web", "front", "v4only", "v6only"):
            return expect
        if (op == "dns" and args[0] != "A") or (program == "blocked" and self.resolver == "plain"):
            return expect
        return {**expect, "tordns": True}

    skip = ()  # what is not looked at in this part, such as the question to the server behind Tor in every lookup of way 'dns4'

    def keep(self, title, program, got, expect, token="", counter=False, group="", name=""):
        expect = {k: v for k, v in expect.items() if k not in self.skip}
        self.cases.append({"title": title, "program": program, "got": got, "expect": expect, "token": token, "counter": counter, "group": group or self.group, "name": name, "tag": getattr(self, "tag", "")})
        return got

    group = ""

    def fact(self, title, passed, seen, counter=False, group=""):
        """A case that was judged where it was measured."""
        self.cases.append({"title": title, "program": "", "done": bool(passed), "seen": seen, "counter": counter, "group": group or self.group, "token": "", "tag": getattr(self, "tag", "")})

    def events(self, path):
        try:
            return [json.loads(line) for line in open(path) if line.startswith("{")]
        except OSError:
            return []

    def judge(self):
        """Puts what the programs saw next to what the servers and the capture saw."""
        if any(c.get("token") for c in self.cases):
            self.case("Planted leak at the end: the capture still works", "tor", "bound", args=("192.168.77.1", "eth0"), expect={"wire": True}, counter=True, group="capture")
        time.sleep(1.5)
        home, inet, tor = self.events(self.home_log), self.events(self.inet_log), self.events(self.tor_log)
        wire = open(self.pcap, "rb").read().lower() if os.path.exists(self.pcap) else b""
        out = []
        for case in self.cases:
            if "done" in case:
                out.append({**{k: case[k] for k in ("title", "program", "counter", "group", "tag", "seen")}, "expected": "", "passed": case["done"]})
                continue
            got, want, token = case["got"], case["expect"], case["token"]
            seen = {k: got[k] for k in ("way", "err", "rcode", "ttl", "results", "after_ms") if got.get(k) not in (None, "")}
            seen["ms"] = got.get("ms")
            if got.get("answers"):
                seen["answers"] = got["answers"]
            addresses = got.get("addrs") or [a.split()[1] for a in got.get("answers", []) if a.split()[0] in ("A", "AAAA")] or ([got["addr"]] if got.get("addr") else [])
            if addresses:
                kinds = {"fake" if is_fake(a) else "real" for a in addresses}
                seen["addr"] = "+".join(sorted(kinds))
            if token:
                asked = [e for e in home if e.get("what") == "dns" and token in e["name"]]
                seen["net"] = len(asked) > 0
                through = [e for e in tor if e.get("what") == "dns" and token in e["name"]]
                seen["tordns"] = len(through) > 0
                if through:
                    seen["tordns_types"] = sorted({e["type"] for e in through})
                socks = [e for e in tor if e.get("what") == "torweb" and (token in e["first"].lower() or token in e["host"])] or [e for e in tor if e.get("what") == "socks" and token in e["host"]]
                seen["tor"] = socks[-1]["form"] if socks else ""
                if socks:
                    seen["user"] = socks[-1]["user"]
                seen["wire"] = token.encode() in wire
                if any(token in e.get("name", "") for e in inet):
                    seen["leak53"] = True
            problems = []
            for key, value in want.items():
                if key == "max_ms":
                    good = got.get("ms") is not None and got["ms"] <= value
                elif key == "min_ms":
                    good = got.get("ms") is not None and got["ms"] >= value
                elif key == "within_ms":
                    good = got.get("after_ms") is not None and got["after_ms"] <= value
                elif key == "err":
                    good = seen.get("err", "") in (value if isinstance(value, (list, tuple)) else [value])
                elif key == "way":
                    good = seen.get("way", "") in (value if isinstance(value, (list, tuple)) else [value])
                elif key == "answers":
                    good = any(value in a for a in got.get("answers", [])) if value else not got.get("answers")
                elif key == "said":
                    good = value in got.get("said", "")
                elif key == "results":
                    good = list(got.get("results", {})) == value
                else:
                    good = seen.get(key, "") == value
                if not good:
                    problems.append(key)
            out.append({"title": case["title"], "program": case["program"], "counter": case["counter"], "group": case["group"], "tag": case["tag"],
                        "expected": want, "seen": seen, "passed": not problems, "problems": problems, "name": re.sub(r"^.*?z\.", "*.", case["name"]) if case["name"] else "",
                        "detail": {k: got[k] for k in ("tries", "addrs", "said", "slowest_ms", "find_ms") if k in got}})
        return out
