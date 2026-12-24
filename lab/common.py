"""Shared by both systems: the recording SOCKS server, the sing-box config of part A and the evaluation."""
import json
import os
import re
import socket
import struct
import sys
import threading
import time

# One port per kind of rule. Every test program has its own address in the documentation range, so a
# connection can be told apart by its target even if sing-box recognises the program wrongly.
PORTS = {"exact": 8001, "regex": 8002, "name": 8003, "folder": 8004, "old": 8005, "wrong": 8006, "case": 8007, "none": 8008}
UDP_PORT = 8009
NET, NET6 = "203.0.113.", "2001:db8::"
TITLES = {
    "exact": "process_path", "regex": "process_path_regex, whole path", "name": "process_name", "folder": "folder rule",
    "old": "pattern of 3.13, other upper and lower case", "wrong": "counter: rules of another program",
    "case": "counter: path and name in other upper and lower case", "none": "counter: no rule", "udp": "UDP, process_path",
}


# ---------------------------------------------------------------- recording SOCKS server

def receive(conn, count):
    data = b""
    while len(data) < count:
        part = conn.recv(count - len(data))
        if not part:
            raise ConnectionError("closed")
        data += part
    return data


def read_target(read):
    kind = read(1)[0]
    if kind == 1:
        host = socket.inet_ntoa(read(4))
    elif kind == 3:
        host = read(read(1)[0]).decode(errors="replace")
    else:
        host = socket.inet_ntop(socket.AF_INET6, read(16))
    return host, struct.unpack("!H", read(2))[0]


class FakeTor:
    """Answers every request itself and writes down the login and the target. Nothing leaves the computer."""

    def __init__(self, host, port, log):
        self.host, self.log, self.lock = host, open(log, "a", encoding="utf-8"), threading.Lock()
        self.listener = socket.create_server((host, port), backlog=512)

    def note(self, **entry):
        with self.lock:
            self.log.write(json.dumps({"t": round(time.time(), 3), **entry}) + "\n")
            self.log.flush()

    def run(self):
        while True:
            conn, _ = self.listener.accept()
            threading.Thread(target=self.serve, args=(conn,), daemon=True).start()

    def serve(self, conn):
        try:
            with conn:
                conn.settimeout(30)
                methods = receive(conn, receive(conn, 2)[1])
                user = password = ""
                if 2 in methods:
                    conn.sendall(b"\x05\x02")
                    user = receive(conn, receive(conn, 2)[1]).decode()
                    password = receive(conn, receive(conn, 1)[0]).decode()
                    conn.sendall(b"\x01\x00")
                else:
                    conn.sendall(b"\x05\x00")
                command = receive(conn, 3)[1]
                host, port = read_target(lambda n: receive(conn, n))
                if command == 3:
                    return self.udp(conn, user)
                self.note(kind="tcp", login=user, password=password, host=host, port=port)
                conn.sendall(b"\x05\x00\x00\x01\x00\x00\x00\x00\x00\x00")
                request = conn.recv(4096)
                if not request.startswith(b"GET"):
                    return None
                path = request.split(b" ")[1]
                if path in (b"/", b""):
                    images = "".join(f'<img src="http://{host}:{p}/i{p}.gif">' for p in PORTS.values() if p != port)
                    body, kind = f"<html><body>WAY={user};{images}</body></html>".encode(), "text/html"
                else:
                    body, kind = f"WAY={user};".encode(), "text/plain"
                conn.sendall(f"HTTP/1.1 200 OK\r\nContent-Type: {kind}\r\nContent-Length: {len(body)}\r\nConnection: close\r\n\r\n".encode() + body)
        except (OSError, ConnectionError, IndexError):
            pass

    def udp(self, conn, user):
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as relay:
            relay.bind((self.host, 0))
            relay.settimeout(10)
            conn.sendall(b"\x05\x00\x00\x01" + socket.inet_aton(self.host) + struct.pack("!H", relay.getsockname()[1]))
            data, sender = relay.recvfrom(4096)
            rest = [data[3:]]

            def read(count):
                part, rest[0] = rest[0][:count], rest[0][count:]
                return part

            host, port = read_target(read)
            self.note(kind="udp", login=user, host=host, port=port)
            header = data[:len(data) - len(rest[0])]
            relay.sendto(header + f"WAY={user};".encode(), sender)
            time.sleep(1)


# ---------------------------------------------------------------- the sing-box config of part A

def listed(value):
    return [] if value is None else value if isinstance(value, list) else [value]


def base(path):
    return re.split(r"[\\/]", path)[-1]


def swap(text):
    return text.swapcase()


def old_pattern(name):
    """The pattern of 3.13 (VpnConfigBuilder.BuildAppPathPatterns)."""
    return rf"(?i)(^|[\\/]){re.escape(name)}($|\.app/)"


def build_config(cases, socks, tun, log_file):
    """A case: id, title, ip, path (what the rule names), name, folder (pattern), wrong (paths of other programs)."""
    rules, outbounds = [], []

    def add(case, kind, port, network, *conditions):
        login = f"{case['id']}~{kind}"
        outbounds.append({"type": "socks", "tag": login, "server": socks[0], "server_port": socks[1], "version": "5",
                          "username": login, "password": "lab"})
        for condition in conditions:
            rules.append({"ip_cidr": [case["ip"] + ("/128" if ":" in case["ip"] else "/32")], "port": [port], "network": [network], **condition, "outbound": login})

    for case in cases:
        ports = case.get("ports", PORTS)
        path, name = case["path"], case.get("name", base(case["path"]))
        conditions = {
            "exact": [{"process_path": case.get("paths", [path])}],
            "regex": [{"process_path_regex": [case.get("regex", "^" + re.escape(path) + "$")]}],
            "name": [{"process_name": case.get("names", [name])}],
            "folder": [{"process_path_regex": [case["folder"]]}] if case.get("folder") else [],
            "old": [{"process_path_regex": [old_pattern(swap(name))]}],
            "wrong": [c for other in listed(case.get("wrong")) for c in ({"process_path": [other]},)]
                     + [{"process_name": ["another-" + name]}, {"process_path_regex": [old_pattern("another-" + name)]}],
            "case": [{"process_path": [swap(path)]}, {"process_name": [swap(name)]}],
        }
        for kind, port in ports.items():
            if conditions.get(kind):
                add(case, kind, port, "tcp", *conditions[kind])
        if case.get("udp"):
            add(case, "udp", UDP_PORT, "udp", {"process_path": [path]})
        if case.get("unknown"):     # last of this case: a connection for which no program was found at all
            action = {"action": "reject"} if case["unknown"] == "refuse" else {"outbound": "unknown"}
            rules.append({"type": "logical", "mode": "and", "rules": [{"ip_cidr": [case["ip"] + "/32"]}, {"process_path_regex": ["."], "invert": True}], **action})
    outbounds.append({"type": "socks", "tag": "none", "server": socks[0], "server_port": socks[1], "version": "5",
                      "username": "none", "password": "lab"})
    outbounds.append({"type": "socks", "tag": "unknown", "server": socks[0], "server_port": socks[1], "version": "5",
                      "username": "unknown", "password": "lab"})
    outbounds.append({"type": "direct", "tag": "direct"})
    # Whatever is not a test address goes out directly: on the Windows runner that keeps its own connection alive.
    rules.append({"ip_cidr": [NET + "0/24", NET6 + "/32"], "outbound": "none"})
    return {
        "log": {"level": "trace", "output": log_file, "timestamp": True},
        "dns": {"servers": [{"type": "local", "tag": "network"}]},
        "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30", "fdfe:dcba:9876::1/126"], "auto_route": True, "dns_mode": "disabled", **tun}],
        "outbounds": outbounds,
        "route": {"auto_detect_interface": True, "default_domain_resolver": "network", "find_process": True, "rules": rules, "final": "direct"},
    }


# ---------------------------------------------------------------- evaluation of part A

def read_log(log_file):
    """Per connection: target, the program sing-box saw, the user, and the rule that matched."""
    connections = {}
    with open(log_file, encoding="utf-8", errors="replace") as lines:
        for line in lines:
            found = re.search(r"\[(\d+) [^\]]*\] (.*)", line.rstrip())
            if not found:
                continue
            entry, text = connections.setdefault(found[1], {"to": None, "path": None, "user": None, "error": None, "match": [], "net": "tcp"}), found[2]
            if target := re.search(r"inbound (packet )?connection to (\S+?):(\d+)$", text):
                entry["to"], entry["net"] = (target[2].strip("[]"), int(target[3])), "udp" if target[1] else "tcp"
            elif program := re.search(r"found process path: (.*?)(?:, user(?: id)?: (\S+))?$", text):
                entry["path"], entry["user"] = program[1], program[2]
            elif failed := re.search(r"failed to search process: (.*)", text):
                entry["error"] = failed[1]
            elif re.match(r"router: (pre-)?match\[", text):
                entry["match"].append(text[8:])
    return connections


def evaluate(cases, log_file, socks_log):
    connections = read_log(log_file)
    logins = {}
    if os.path.exists(socks_log):
        with open(socks_log, encoding="utf-8") as lines:
            for line in lines:
                entry = json.loads(line)
                logins.setdefault((entry["kind"], entry["host"], entry["port"]), []).append(entry["login"])
    rows = []
    for case in cases:
        mine = [c for c in connections.values() if c["to"] and c["to"][0] == case["ip"]]
        paths = sorted({c["path"] or f"(no program: {c['error']})" for c in mine if c["path"] or c["error"]})
        want = {kind: kind in ("exact", "regex", "name", "folder", "old", "udp") for kind in PORTS} | {"udp": True} | case.get("want", {})
        checks = {}
        ports = dict(case.get("ports", PORTS))
        if not case.get("folder"):
            ports.pop("folder", None)
        for kind, port in ports.items():
            seen = logins.get(("tcp", case["ip"], port), [])
            checks[kind] = check(case, kind, want[kind], seen)
        if case.get("udp"):
            checks["udp"] = check(case, "udp", want["udp"], logins.get(("udp", case["ip"], UDP_PORT), []))
        rows.append({"id": case["id"], "title": case["title"], "listed": case.get("listed", ""), "rule_path": case["path"],
                     "seen_paths": paths, "users": len({c["user"] for c in mine if c["user"]}), "connections": len(mine),
                     "expected_seen": case.get("seen", case["path"]), "path_ok": bool(paths) and paths == listed(case.get("seen", case["path"])),
                     "checks": checks})
    return rows


# Many connections, short lives, sockets without a fixed target: is the program always found?
# In the mode "only some apps" a connection whose program is not found would go out past Tor.
# "unknown": a last rule takes what has no program (process_path_regex "." turned around) to a way of its own, or refuses it.
def udp_exit(pause):
    return lambda ip: ["-udpexit", ip, str(UDP_PORT), str(pause)]


STRESS = [
    ("udp4", "UDP from 100 sockets without a fixed target (IPv4)", "udp", 1, lambda ip: ["-udpopen", "udp4", ip, str(UDP_PORT), "100"], "mark"),
    ("udpdual", "UDP from 100 sockets without a fixed target (IPv6 socket, IPv4 target)", "udp", 1, lambda ip: ["-udpopen", "udp", ip, str(UDP_PORT), "100"], "mark"),
    ("udpexit0", "100 starts, one datagram, program ends at once", "udp", 100, udp_exit(0), "mark"),
    ("udpexit10", "the same, program ends after 10 ms", "udp", 100, udp_exit(10), "mark"),
    ("udpexit50", "the same, program ends after 50 ms", "udp", 100, udp_exit(50), "mark"),
    ("udpexit250", "the same, program ends after 250 ms", "udp", 100, udp_exit(250), "mark"),
    ("udpexitno", "100 starts, program ends at once, connections without a program are refused", "udp", 100, udp_exit(0), "refuse"),
    ("udpclose", "One program, 100 datagrams, each socket closed at once, the program goes on", "udp", 1, lambda ip: ["-udpclose", ip, str(UDP_PORT), "100"], "mark"),
    ("tcpexit", "200 starts, one request, program ends without waiting", "tcp", 200, lambda ip: ["-tcpexit", ip, "8001"], "mark"),
    ("starts", "400 starts of a program, one connection each, 25 at a time", "tcp", 400, lambda ip: [ip, "8001"], "mark"),
    ("many", "3000 short connections of one program, 60 at a time", "tcp", 1, lambda ip: ["-many", ip, "8001", "3000", "60"], "mark"),
]


def stress_cases(install, foreign=None):
    """Adds the cases to the config; the numbers come from tally(). foreign: a case whose program the core cannot see."""
    made = []
    for ident, title, kind, starts, arguments, unknown in STRESS + ([foreign] if foreign else []):
        path = str(install(ident))
        case = {"id": "s-" + ident, "title": title, "ip": NET + str(101 + len(made)), "path": path, "ports": {"exact": 8001}, "udp": kind == "udp", "kind": kind, "starts": starts,
                "arguments": arguments, "unknown": unknown}
        made.append(case)
    return made


def run_stress(made, prefix, foreign=None, note=print):
    import subprocess
    for case in made:
        start = foreign if case["id"] == "s-foreign" else [*prefix, case["path"]]
        command, left, lock, began = [*start, *case["arguments"](case["ip"])], [case["starts"]], threading.Lock(), time.time()

        def worker():
            while True:
                with lock:
                    if not left[0]:
                        return
                    left[0] -= 1
                try:
                    subprocess.run(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=60, check=False)
                except subprocess.TimeoutExpired:
                    pass

        rows = [threading.Thread(target=worker) for _ in range(min(25, case["starts"]))]
        [row.start() for row in rows]
        [row.join() for row in rows]
        time.sleep(1)
        note("stress", case["id"], f"{time.time() - began:.1f} s")


def tally(made, log_file, socks_log):
    connections, logins = read_log(log_file), {}
    with open(socks_log, encoding="utf-8") as lines:
        for line in lines:
            entry = json.loads(line)
            logins.setdefault((entry["kind"], entry["host"]), []).append(entry["login"])
    rows = []
    for case in made:
        seen = logins.get((case["kind"], case["ip"]), [])
        mine = [c for c in connections.values() if c["to"] and c["to"][0] == case["ip"]]
        right, unknown = sum(login.startswith(case["id"]) for login in seen), sum(login == "unknown" for login in seen)
        errors = sorted({re.sub(r" for .*|\(.*?\)", "", c["error"]) for c in mine if c["error"]})
        rows.append({"title": case["title"], "way": len(seen), "right": right, "unknown": unknown, "past": len(seen) - right - unknown, "refused": sum("reject" in " ".join(c["match"]) for c in mine),
                     "in log": len(mine), "not found in log": sum(c["path"] is None for c in mine), "errors": errors})
    lines = ["### Is the program found every time?", "", "| Case | Reached a way out | By the rule of the program | Not found, by the rule for connections without a program | Past both | Refused | Log: connections without a program |", "|---|---|---|---|---|---|---|"]
    lines += [f"| {r['title']} | {r['way']} | {r['right']} | {r['unknown']} | {r['past']} | {r['refused']} | {r['not found in log']} of {r['in log']} {'; '.join(r['errors'])} |" for r in rows]
    return rows, "\n".join(lines) + "\n"


def check(case, kind, expected, seen):
    hit = f"{case['id']}~{kind}"
    if not seen:
        return {"expected": expected, "seen": "no connection", "ok": False}
    ways = sorted(set(seen))
    matched = ways == [hit]
    if not matched and ways != ["none"]:
        return {"expected": expected, "seen": "mixed " + ",".join(ways), "ok": False}
    return {"expected": expected, "seen": matched, "ok": matched == expected}


def table(rows, heading):
    kinds = ["exact", "regex", "name", "folder", "old", "wrong", "case", "none", "udp"]
    words = {True: "yes", False: "no"}
    lines = [f"### {heading}", "",
             "Each cell: did the rule match. A cell with !! is not what was expected.", "",
             "| Program | Path in sing-box's log | as expected | " + " | ".join(TITLES[k] for k in kinds) + " |",
             "|---|---|---|" + "---|" * len(kinds)]
    for row in rows:
        cells = []
        for kind in kinds:
            result = row["checks"].get(kind)
            cells.append("" if result is None else words.get(result["seen"], result["seen"]) + ("" if result["ok"] else " !!"))
        seen = "<br>".join(f"`{p}`" for p in row["seen_paths"]) or "nothing seen"
        lines.append(f"| {row['title']} | {seen} | {'yes' if row['path_ok'] else 'no !!'} | " + " | ".join(cells) + " |")
    bad = [f"{row['id']}: " + ", ".join(k for k, v in row["checks"].items() if not v["ok"]) + ("" if row["path_ok"] else " path")
           for row in rows if not row["path_ok"] or any(not v["ok"] for v in row["checks"].values())]
    lines += ["", f"{len(rows) - len(bad)} of {len(rows)} programs exactly as expected." + (" Not: " + "; ".join(bad) if bad else ""), ""]
    lines += ["| Program | Path the rule was made from | Where that path comes from |", "|---|---|---|"]
    lines += [f"| {row['title']} | `{row['rule_path']}` | {row['listed']} |" for row in rows]
    return "\n".join(lines) + "\n"


def lab_lines(log_file, ips, limit=4000):
    """Only the log lines of the test connections, so that nothing about the machine itself gets into the artifact."""
    wanted, kept = set(), []
    with open(log_file, encoding="utf-8", errors="replace") as lines:
        all_lines = lines.readlines()
    for line in all_lines:
        found = re.search(r"\[(\d+) [^\]]*\]", line)
        if found and any(re.search(re.escape(ip) + r"\b", line) for ip in ips):
            wanted.add(found[1])
    for line in all_lines:
        found = re.search(r"\[(\d+) [^\]]*\]", line)
        if found and found[1] in wanted:
            kept.append(line)
    return kept[:limit]


def sniff(card, out):
    """Counts what is on the wire of one network card, per target address and protocol."""
    wire = socket.socket(socket.AF_PACKET, socket.SOCK_DGRAM, socket.htons(0x0800))
    wire.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 8 << 20)
    wire.bind((card, 0))
    wire.settimeout(0.5)
    counts, changed = {}, False
    open(out, "w").write("{}")
    while True:
        try:
            packet, origin = wire.recvfrom(2048)
            if origin[2] == socket.PACKET_OUTGOING:
                continue        # answers of the computer itself
            head = (packet[0] & 15) * 4
            fresh = packet[9] == 17 or packet[9] == 6 and packet[head + 13] & 0x12 == 0x02     # datagrams, and the first packet of a TCP connection
            if fresh:
                key = f"{socket.inet_ntoa(packet[16:20])} {'udp' if packet[9] == 17 else 'tcp'}"
                counts[key] = counts.get(key, 0) + 1
                changed = True
                continue
        except TimeoutError:
            pass
        if changed:
            with open(out, "w") as file:
                json.dump(counts, file)
            changed = False


if __name__ == "__main__" and sys.argv[1] == "sniff":
    sniff(sys.argv[2], sys.argv[3])
if __name__ == "__main__" and sys.argv[1] == "fakesocks":
    FakeTor(sys.argv[2], int(sys.argv[3]), sys.argv[4]).run()
