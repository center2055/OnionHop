"""Compares what the real sing-box does with every row of tests/OnionHop.Tests/Tunnel/routes.txt.

    python3 tunnel-lab.py <sing-box> <folder for the results>          (as root)

It builds a computer and an outside world of their own in two network namespaces, so nothing reaches a real network:

    pc     the test programs, sing-box with a stored configuration and a stand-in for Tor's SOCKS port
    out    the router with its DNS server, a printer behind it, and the internet

The test programs are copies of Python with this file, because sing-box tells programs apart by their path. It runs only
on a throwaway machine of GitHub and always ends well: the result is in result.md.
"""
import json
import os
import pathlib
import queue
import shutil
import socket
import ssl
import struct
import subprocess
import sys
import threading
import time

TUNNEL_TESTS = pathlib.Path(__file__).resolve().parent.parent / "tests" / "OnionHop.Tests" / "Tunnel"
WORK = pathlib.Path("/opt/programs")
LAB = WORK / "lab" / "ci" / "tunnel-lab.py"
# The server behind Tor reads its certificate and its distance here before every connection.
CERTIFICATE, ROUND_TRIP = WORK / "behind-tor.pem", WORK / "behind-tor.seconds"
ROUTER, HOME6, TOR_PORT, ONION_PORT, DNS_BEHIND_TOR = "192.168.7.1", "fd77::1", 9050, 9081, "192.0.2.53"
TYPES = {"A": 1, "PTR": 12, "MX": 15, "TXT": 16, "AAAA": 28, "SRV": 33, "HTTPS": 65}
KINDS = {"tcp": socket.SOCK_STREAM, "udp": socket.SOCK_DGRAM}


def read_tables():
    tables, current = {}, None
    for line in (TUNNEL_TESTS / "routes.txt").read_text(encoding="utf-8").splitlines():
        if line.startswith("== "):
            current = tables.setdefault(line[3:], [])
        elif line.strip() and not line.startswith("#"):
            # The mark in brackets says where a row was measured before.
            current.append([cell.split("[")[0].strip() for cell in line.split("|")])
    return tables


TABLES = read_tables()
ADDRESSES = dict(TABLES["addresses"])


# --- questions and answers of DNS ----------------------------------------------------------------------------------

def pack_name(name):
    return b"".join(bytes([len(part)]) + part.encode() for part in name.split(".")) + b"\0"


def read_question(data):
    parts, place = [], 12
    while data[place]:
        parts.append(data[place + 1:place + 1 + data[place]].decode())
        place += 1 + data[place]
    return ".".join(parts).lower(), struct.unpack("!H", data[place + 1:place + 3])[0], place + 5


def answer_question(data, who, log):
    """The router and the server behind Tor know the same names, so only the log tells them apart."""
    name, number, end = read_question(data)
    log(f"asked {who} {name} {number}")
    known = ADDRESSES.get(name)
    records = {
        1: socket.inet_aton(known or "0.0.0.0"), 12: pack_name("some.example"), 15: b"\0\1" + pack_name("mail.example"),
        16: b"\4text", 28: socket.inet_pton(socket.AF_INET6, HOME6) if name == "printer.lan" else None, 33: struct.pack("!HHH", 0, 0, 631) + pack_name("some.example"),
    }
    record = records.get(number) if known else None
    head = data[:2] + struct.pack("!HHHHH", 0x8180 | (0 if known else 3), 1, 1 if record else 0, 0, 0)
    return head + data[12:end] + (b"\xc0\x0c" + struct.pack("!HHIH", number, 1, 60, len(record)) + record if record else b"")


def ask(server, name, kind, protocol="udp"):
    """What came back: a made-up address, a real one, or why there is none."""
    question = struct.pack("!HHHHHH", 7, 0x0100, 1, 0, 0, 0) + pack_name(name) + struct.pack("!HH", TYPES[kind], 1)
    with socket.socket(socket.AF_INET, KINDS[protocol]) as sock:
        sock.settimeout(6)
        try:
            sock.connect((server, 53))
            sock.sendall(question if protocol == "udp" else struct.pack("!H", len(question)) + question)
            data = sock.recv(2000)[0 if protocol == "udp" else 2:]
        except TimeoutError:
            return "no answer"
        except OSError:
            return "no connection"
    if len(data) < 12:
        return "no connection"
    code, count = data[3] & 15, struct.unpack("!H", data[6:8])[0]
    if code:
        return {2: "failed", 3: "not there", 5: "refused"}.get(code, f"error {code}")
    if not count:
        return "empty"
    made_up = kind == "A" and data[-4] == 198 and data[-3] in (18, 19) or kind == "AAAA" and data[-16:-14] == b"\xfd\x6f"
    return "fake" if made_up else "real"


# --- the test programs ---------------------------------------------------------------------------------------------

def hello(name):
    """The first packet of an encrypted connection, which says the name of the site."""
    out = ssl.MemoryBIO()
    try:
        ssl.create_default_context().wrap_bio(ssl.MemoryBIO(), out, server_hostname=name).do_handshake()
    except ssl.SSLWantReadError:
        return out.read()


def ping(address):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM, socket.IPPROTO_ICMP) as sock:
        sock.settimeout(3)
        sock.setsockopt(socket.IPPROTO_IP, 11, 1)  # IP_RECVERR: a refusal becomes an error
        try:
            sock.connect((address, 0))
            sock.send(struct.pack("!BBHHH", 8, 0, 0xF7FE, 0, 1))
            sock.recv(1000)
            return "direct"
        except TimeoutError:
            return "no answer"
        except OSError:
            return "refused"


def attempt(target, protocol, port, says):
    if port == 53:
        # The tunnel also answers a blocked program, with a refusal.
        return {"real": "direct", "no connection": "refused", "no answer": "no answer"}.get(ask(target, "site.example", "A", protocol), "tunnel answers")
    try:
        family = socket.AF_INET if protocol == "icmp" else socket.AF_UNSPEC
        address = socket.getaddrinfo(target, port or None, family, KINDS.get(protocol, socket.SOCK_DGRAM))[0]
    except socket.gaierror as error:
        return "refused" if error.errno == socket.EAI_AGAIN else "no address"
    if protocol == "icmp":
        return ping(address[4][0])
    with socket.socket(address[0], address[1]) as sock:
        sock.settimeout(6)
        try:
            sock.connect(address[4])
            sock.sendall(hello(says) if says else b"question")
            return sock.recv(1000).decode() or "refused"
        except TimeoutError:
            return "no answer"
        except OSError:
            return "refused"


def through_port(target, port):
    """As a browser on Windows, which gets the port for .onion names from the proxy file."""
    with socket.create_connection(("127.0.0.1", ONION_PORT), 6) as sock:
        try:
            sock.sendall(f"CONNECT {target}:{port} HTTP/1.1\r\nHost: {target}:{port}\r\n\r\n".encode())
            if b" 200 " not in sock.recv(1000):
                return "refused"
            sock.sendall(b"question")
            return sock.recv(1000).decode() or "refused"
        except OSError:
            return "refused"


def fire(target, port):
    """One packet per socket, which is closed at once: sing-box then finds no program for it."""
    for _ in range(20):
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.sendto(b"gone", (target, port))
        time.sleep(0.02)
    return ""


def hang_up(target, port):
    """One connection after the other, each closed before anybody can answer it. For most of them sing-box finds no program."""
    for _ in range(20):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
            sock.setblocking(False)
            sock.connect_ex((target, port))
        time.sleep(0.05)
    return ""


# --- the other sides -----------------------------------------------------------------------------------------------

def serve(role, log_file):
    out = open(log_file, "a", buffering=1, encoding="utf-8")

    def log(line):
        out.write(line + "\n")

    def start(work, *values):
        threading.Thread(target=work, args=values, daemon=True).start()

    def take(sock, size):
        data = b""
        while len(data) < size and (part := sock.recv(size - len(data))):
            data += part
        return data

    def questions(sock):
        while len(size := take(sock, 2)) == 2:
            answer = answer_question(take(sock, struct.unpack("!H", size)[0]), "network", log)
            sock.sendall(struct.pack("!H", len(answer)) + answer)

    def tcp(sock, port):
        with sock:
            if port == 53:
                questions(sock)
            elif sock.recv(4000):
                sock.sendall(b"direct")
            else:
                log(f"tcp {sock.getsockname()[0].removeprefix('::ffff:')} {port} gone")

    def udp(address, port):
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sock.bind((address, port))
        while True:
            data, sender = sock.recvfrom(4000)
            log(f"udp {address} {port} {'gone' if data == b'gone' else ''}")
            sock.sendto(answer_question(data, "network", log) if port == 53 else b"direct", sender)

    def far(sock, round_trip):
        """The same connection at the end of a long way: every byte arrives half a round trip later."""
        def leave(source, line):
            data = True
            while data:
                try:
                    data = source.recv(4000)
                except OSError:
                    data = b""
                line.put((time.monotonic() + round_trip / 2, data))

        def arrive(target, line):
            try:
                while (item := line.get())[1]:
                    time.sleep(max(0, item[0] - time.monotonic()))
                    target.sendall(item[1])
                target.shutdown(socket.SHUT_WR)
            except OSError:
                pass  # The other side has gone.

        near, end = socket.socketpair()
        for source, target in ((sock, end), (end, sock)):
            line = queue.Queue()
            start(leave, source, line)
            start(arrive, target, line)
        return near

    def encrypted_questions(sock):
        """HTTP/2 with what a small question and its answer need. The real servers speak it too, so the number of round trips is the same."""
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(CERTIFICATE)
        context.set_alpn_protocols(["h2"])
        settings, ping, headers, last, answered = 4, 6, 1, 1, 1
        with context.wrap_socket(sock, server_side=True) as sock:
            def send(kind, flags, stream, data=b""):
                sock.sendall(struct.pack("!I", len(data))[1:] + bytes([kind, flags]) + struct.pack("!I", stream) + data)

            take(sock, 24)
            send(settings, 0, 0)
            bodies = {}
            while len(head := take(sock, 9)) == 9:
                kind, flags, stream = head[3], head[4], struct.unpack("!I", head[5:])[0]
                data = take(sock, int.from_bytes(head[:3], "big"))
                if kind in (settings, ping) and not flags & answered:
                    send(kind, answered, 0, data if kind == ping else b"")
                elif kind == 0:
                    bodies[stream] = bodies.get(stream, b"") + data
                    if flags & last:
                        send(headers, 4, stream, b"\x88")  # ":status: 200"
                        send(0, last, stream, answer_question(bodies.pop(stream), "through-tor", log))

    def socks(sock):
        """Tor's side of SOCKS 5: takes the login, writes down what is wanted and lets nothing out."""
        with sock:
            methods, login = take(sock, take(sock, 2)[1]), ""
            sock.sendall(b"\5\2" if 2 in methods else b"\5\0")
            if 2 in methods:
                user = take(sock, take(sock, 2)[1]).decode()
                login = f", login {take(sock, take(sock, 1)[0]).decode()}" + ("" if user == "<torS0X>0" else f" as {user}")
                sock.sendall(b"\1\0")
            _, command, _, kind = take(sock, 4)
            if kind == 3:
                host = take(sock, take(sock, 1)[0]).decode()
            else:
                host = socket.inet_ntop(*((socket.AF_INET, take(sock, 4)) if kind == 1 else (socket.AF_INET6, take(sock, 16))))
            port = struct.unpack("!H", take(sock, 2))[0]
            log(f"tor {host} {port}{login}{'' if command == 1 else ' NOT A CONNECTION'}")
            is_server = (host, port) == (DNS_BEHIND_TOR, 443)
            round_trip = float(ROUND_TRIP.read_text()) if is_server else 0
            time.sleep(round_trip)
            sock.sendall(b"\5\0\0\1\0\0\0\0\0\0" if command == 1 else b"\5\7\0\1\0\0\0\0\0\0")
            if is_server:
                try:
                    encrypted_questions(far(sock, round_trip) if round_trip else sock)
                except OSError as error:
                    log(f"server behind tor: {error}")
            elif sock.recv(4000):
                sock.sendall(f"Tor{login} to {host}".encode())

    def listen(work, family, address, port, *values):
        server = socket.create_server((address, port), family=family, backlog=128, dualstack_ipv6=family == socket.AF_INET6)
        while True:
            start(work, server.accept()[0], *values)

    if role == "tor":
        listen(socks, socket.AF_INET, "127.0.0.1", TOR_PORT)
    targets = {(row[1].split(" ")[0], *row[2].split(" ")) for row in TABLES["connections"]}
    for port in {int(way[1]) for _, *way in targets if way[0] == "tcp"}:
        start(listen, tcp, socket.AF_INET6, "::", port, port)
    for address, port in {(ADDRESSES.get(target, target), int(way[1])) for target, *way in targets if way[0] == "udp"} | {(ROUTER, 53)}:
        if address[0].isdigit() and not address.startswith("198.1"):
            start(udp, address, port)
    threading.Event().wait()


# --- the computer --------------------------------------------------------------------------------------------------

class Lab:
    def __init__(self, box, results):
        self.box, self.results = box, pathlib.Path(results)
        self.log, self.wire = self.results / "outside.log", self.results / "wire.txt"
        self.lines, self.running = [], []

    def say(self, line):
        print(line, flush=True)
        self.lines.append(line)

    def inside(self, name, *command, **options):
        return subprocess.Popen(["ip", "netns", "exec", name, *map(str, command)], stdin=subprocess.DEVNULL, **options)

    def build(self):
        def sh(text):
            subprocess.run(["bash", "-ec", text], check=True, timeout=60)

        sh(f"""
            mkdir -p /etc/netns/pc; printf 'search corp.example\\nnameserver {ROUTER}\\n' > /etc/netns/pc/resolv.conf
            for n in pc out; do ip netns add $n; ip netns exec $n sysctl -qw net.ipv6.conf.all.accept_dad=0 net.ipv6.conf.default.accept_dad=0 net.ipv4.conf.all.rp_filter=0 net.ipv4.conf.default.rp_filter=0; ip -n $n link set lo up; done
            ip netns exec pc sysctl -qw net.ipv4.ping_group_range='0 2147483647'
            ip link add eth0 netns pc type veth peer name lan0 netns out
            ip -n out addr add {ROUTER}/24 dev lan0; ip -n out addr add {HOME6}/64 dev lan0 nodad; ip -n out link set lan0 up
            ip -n pc addr add 192.168.7.10/24 dev eth0; ip -n pc addr add fd77::10/64 dev eth0 nodad; ip -n pc link set eth0 up
            ip -n pc route add default via {ROUTER}; ip -n pc -6 route add default via {HOME6}
            for net in 192.168.1.0/24 192.0.2.0/24 198.51.100.0/24 203.0.113.0/24; do ip -n out route add local $net dev lo; done
            ip -n out -6 route add local 2001:db8::/32 dev lo
            for name in right.53 other.54; do
                openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes -days 2 -subj /CN=lab -addext subjectAltName=IP:192.0.2.${{name#*.}} -keyout {WORK}/${{name%.*}}.key -out {WORK}/${{name%.*}}.crt 2>&1
            done""")
        self.behind_tor("right")
        self.start(self.inside("out", sys.executable, __file__, "serve", "out", self.log))
        self.start(self.inside("pc", sys.executable, __file__, "serve", "tor", self.log))

    def start(self, process):
        self.running.append(process)
        return process

    def program(self, name):
        """Where the stored configurations expect the program."""
        path = pathlib.Path(self.engine[["tor", "bridge"].index(name)]) if name in ("tor", "bridge") else WORK / name
        if not path.exists():
            path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(os.path.realpath(sys.executable), path)
        return path

    def run(self, name, *command):
        done = subprocess.run(["ip", "netns", "exec", "pc", "setpriv", "--reuid=65534", "--regid=65534", "--clear-groups", self.program(name), LAB, *map(str, command)],
                              capture_output=True, text=True, timeout=60, env={"PYTHONHOME": "/usr", "PATH": "/usr/sbin:/usr/bin"})
        return done.stdout.strip() if done.returncode == 0 else f"the test program failed: {done.stderr.strip()[-200:]}"

    def behind_tor(self, certificate, round_trip=0):
        """Who answers at the address of the DNS server behind Tor from now on, and how far away it is in seconds."""
        CERTIFICATE.write_text((WORK / f"{certificate}.key").read_text() + (WORK / f"{certificate}.crt").read_text())
        ROUND_TRIP.write_text(str(round_trip))

    def tunnel(self, name, change=None, system="linux", trusted="right"):
        """
        Starts sing-box with a stored configuration. "change" takes a rule away to see whether that is found. "trusted" is the
        certificate of the lab that sing-box takes for a public one. Without it the server behind Tor is as in the file.
        """
        config = json.loads((TUNNEL_TESTS / "configs" / f"{name}.{system}.json").read_text(encoding="utf-8"))
        self.engine = next(rule["process_path"] for rule in config["route"]["rules"] if "process_path" in rule)
        if trusted:
            self.server_behind_tor(config)["tls"] = {"certificate": (WORK / f"{trusted}.crt").read_text().splitlines()}
        if change:
            change(config)
        for entry in config["route"].get("rule_set", []):
            wanted = [value for tag, value in TABLES["lists"] if tag == entry["tag"]]
            source = pathlib.Path(entry["path"]).with_suffix(".json")
            source.parent.mkdir(parents=True, exist_ok=True)
            source.write_text(json.dumps({"version": 2, "rules": [{"ip_cidr" if "/" in wanted[0] else "domain_suffix": wanted}]}))
            subprocess.run([self.box, "rule-set", "compile", source, "-o", entry["path"]], check=True, timeout=30)
        file, output = self.results / "running.json", self.results / f"{name}.log"
        file.write_text(json.dumps(config))
        # Without this, sing-box finds the name service of the real machine and changes its settings.
        hidden = ["sh", "-c", 'mount -t tmpfs tmpfs /run/dbus && exec "$@"', "sh"]
        with open(output, "w") as log:
            box = self.start(self.inside("pc", *hidden, self.box, "run", "--disable-color", "-c", file, stdout=log, stderr=subprocess.STDOUT))
        for _ in range(100):
            if "sing-box started" in output.read_text() or box.poll() is not None:
                break
            time.sleep(0.1)
        if box.poll() is not None:
            raise RuntimeError(f"sing-box did not start with {name}: {output.read_text()[-500:]}")
        time.sleep(1)
        if control := config.get("experimental", {}).get("clash_api"):
            before = self.run("mail", "ask", ROUTER, "country.example", "A")
            switch = self.inside("pc", "curl", "-s", "-m", 10, "-o", "/dev/null", "-w", "%{http_code}", "-X", "PATCH", "-H", f"Authorization: Bearer {control['secret']}",
                                 "-d", '{"mode": "ready"}', f"http://{control['external_controller']}/configs", stdout=subprocess.PIPE, text=True)
            answer = switch.communicate(timeout=20)[0]
            if (before, answer) != ("fake", "204"):
                raise RuntimeError(f"before Tor was ready country.example gave {before} instead of fake, or the switch answered {answer} instead of 204")
        return box

    @staticmethod
    def server_behind_tor(config):
        return next(server for server in config["dns"]["servers"] if server["tag"] == "through-tor")

    def stop(self, process):
        process.terminate()
        process.wait(20)
        time.sleep(0.5)

    # --- the tables ---

    def connection(self, row, column):
        """None, or what is not as the table says."""
        program, target, way, expected = row[0], row[1], row[2].split(" "), row[column]
        target, _, says = target.partition(" (")
        port = int(way[1]) if len(way) > 1 else 0
        if program == "nobody" and way[0] == "udp":
            before = self.count_gone(target, port)
            self.run("mail", "fire", target, port)
            time.sleep(1)
            got = "refused" if self.count_gone(target, port) == before else "direct"
        elif program == "nobody" and way[0] == "tcp":
            before = len(self.log.read_text().splitlines())
            self.run("mail", "hang_up", target, port)
            time.sleep(1)
            heard = self.log.read_text().splitlines()[before:]
            got = "direct" if f"tcp {target} {port} gone" in heard else "Tor" if f"tor {target} {port}" in heard else "nothing"
        else:
            got = self.run("mail" if program == "nobody" else program, "attempt", target, way[0], port, says.rstrip(")"))
        way_out, _, host = got.partition(" to ")
        # Tor must get the name and never an address that was looked up elsewhere.
        fits = way_out == expected and (not host or host == target)
        return None if fits else f"{program} to {row[1]}, {row[2]}: expected {expected}, but {got}"

    def count_gone(self, target, port):
        return self.log.read_text().splitlines().count(f"udp {target} {port} gone")

    def question(self, row):
        program, name, kind, expected = row[:4]
        # In capitals, because the tunnel must find its rules for them too.
        got = self.run(program, "ask", ROUTER, name.upper(), kind)
        if got != "fake":
            asked = [line.split(" ")[1] for line in self.log.read_text().splitlines() if line.startswith("asked ") and line.split(" ")[2:] == [name, str(TYPES[kind])]]
            got = asked[-1] if asked and got in ("real", "not there") else got
        return None if got == expected else f"{program} asks for {name} {kind}: expected {expected}, but {got}"

    def capture(self, rows, column):
        """Runs rows while everything on the network card is written down. Returns what was wrong and the packets."""
        with open(self.wire, "w") as file:
            card = self.inside("pc", "tcpdump", "-i", "eth0", "-nn", "-l", "--immediate-mode", "ip or (ip6 and not icmp6)", stdout=file, stderr=subprocess.DEVNULL)
            time.sleep(2)
            wrong = [problem for row in rows if (problem := self.connection(row, column))]
            time.sleep(1)
            self.stop(card)
        # tcpdump says goodbye with an empty line.
        return wrong, self.wire.read_text().strip().splitlines()

    def table(self, name, column):
        box = self.tunnel(name)
        rows = TABLES["connections"]
        # A connection of nobody comes from the Tor program here.
        silent = [row for row in rows if (row[0] == "mail" or (row[0] == "nobody" and row[2].startswith("tcp"))) and row[column] != "direct"]
        wrong, packets = self.capture(silent, column)
        wrong += [problem for row in rows if row not in silent and (problem := self.connection(row, column))]
        questions = TABLES["questions"] if column == 3 else []
        wrong += [problem for row in questions if (problem := self.question(row))]
        self.say(f"- {name}: **{len(rows) + len(questions) - len(wrong)} of {len(rows) + len(questions)}** rows as in the table")
        self.say(f"- {name}: **{len(packets)} packets** on the network card during {len(silent)} rows of the Tor program (expected 0)")
        self.stop(box)
        return [f"{name}: {problem}" for problem in wrong + packets[:5]]

    def fault(self, title, leave_out, rows):
        """A rule is missing. The rows that belong to it have to notice."""
        def change(config):
            rules = config["route"]["rules"]
            left = [rule for rule in rules if not leave_out(rule)]
            if len(left) != len(rules) - 1:
                raise RuntimeError(f"{title}: {len(rules) - len(left)} rules instead of one")
            config["route"]["rules"] = left

        box = self.tunnel("everything-some-apps", change)
        wrong, packets = self.capture([row for row in TABLES["connections"] if rows(row)], 4)
        self.stop(box)
        self.say(f"- planted fault, {title}: {len(wrong)} rows wrong and {len(packets)} packets on the network card (expected both above 0)")
        return [] if wrong and packets else [f"The planted fault was not found: {title}"]

    def programs(self):
        wrong = []
        for case in dict.fromkeys(row[0] for row in TABLES["programs"]):
            box = self.tunnel(case)
            rows = [[path, "site.example", "tcp 443", expected] for name, path, expected in TABLES["programs"] if name == case]
            wrong += [f"{case}: {problem}" for row in rows if (problem := self.connection(row, 3))]
            self.stop(box)
        self.say(f"- ways to choose a program: **{len(TABLES['programs']) - len(wrong)} of {len(TABLES['programs'])}** rows as in the table")
        return wrong

    def without_ipv6(self):
        """The network has IPv6 and the tunnel has not. Nothing may leave by IPv6, and the printer is still found."""
        inside = [["mail", "printer.lan", "tcp 631", "direct"], ["mail", "site.example", "tcp 443", "Tor"]]
        box = self.tunnel("no-ipv6")
        wrong, packets = self.capture([["mail", "2001:db8::1", way, "refused"] for way in ("tcp 443", "udp 443")], 3)
        wrong += [problem for row in inside if (problem := self.connection(row, 3))]
        wrong += [f"{name} has an IPv6 address" for name in ("printer.lan", "site.example") if self.run("mail", "ask", ROUTER, name, "AAAA") != "empty"]
        self.stop(box)
        subprocess.run(["ip", "netns", "exec", "pc", "sysctl", "-qw", "net.ipv6.conf.all.disable_ipv6=1"], check=True, timeout=20)
        box = self.tunnel("no-ipv6")
        wrong += [f"IPv6 is off in the system: {problem}" for row in inside if (problem := self.connection(row, 3))]
        self.stop(box)
        self.say(f"- no-ipv6: **{8 - len(wrong)} of 8** answers right, **{len(packets)} packets** on the network card while the Tor program tried IPv6 (expected 0)")
        return [f"no-ipv6: {problem}" for problem in wrong + packets[:5]]

    def onion_port(self):
        """The port exists only on Windows, but it is the same program. Without the adapter the rest of that file runs here too."""
        box = self.tunnel("onion", lambda config: config["inbounds"].pop(0), "windows")
        before = len(self.log.read_text().splitlines())
        rows = [("abc.onion", "80", "Tor to abc.onion"), *((name, port, "refused") for name, port in
                (("abc.onion.", "80"), ("site.example", "443"), ("printer.lan", "631"), ("192.168.1.9", "631"), ("192.0.2.1", "443")))]
        wrong = [f"{name}, {port}: expected {expected}, but {got}" for name, port, expected in rows if (got := self.run("other", "through-port", name, port)) != expected]
        heard = [line for line in self.log.read_text().splitlines()[before:] if line != "tor abc.onion 80"]
        self.stop(box)
        self.say(f"- the port for .onion names: **{len(rows) - len(wrong)} of {len(rows)}** answers right, others heard {len(heard)} times of it (expected 0)")
        return [f"onion port: {problem}" for problem in wrong + heard[:5]]

    def bad_exit(self):
        """It can put itself in the place of the DNS server behind Tor. No program may leave past Tor by its answer."""
        answers = {
            "the right one": ("right", "right", 0),
            "an unknown certificate": ("right", None, 0),
            "the certificate of another site": ("other", "other", 0),
            "the right one, but far away": ("right", "right", 2),
            "nobody, and Tor says nothing": ("right", "right", 60),
        }
        problems, table = [], TABLES["server behind tor"]
        for title in dict.fromkeys(row[0] for row in table):
            certificate, trusted, round_trip = answers[title]
            self.behind_tor(certificate, round_trip)
            box = self.tunnel("everything", trusted=trusted)
            before = len(self.log.read_text().splitlines())
            rows = [[program, target, "tcp 443", goes, asked] for name, program, target, asked, goes in table if name == title]
            silent = [row for row in rows if row[3].startswith("Tor")]
            wrong, packets = self.capture(silent, 3)
            wrong += [problem for row in rows if row not in silent and (problem := self.connection(row, 3))]
            wrong += [problem for row in rows if (problem := self.question([row[0], row[1], "A", row[4]]))]
            heard = [line for line in self.log.read_text().splitlines()[before:] if line.startswith("asked through-tor")]
            if comes_back := trusted == "right":
                # What went wrong before must not stick.
                self.behind_tor("right")
                wrong += [f"afterwards {problem}" for problem in [self.question(["mail", "country.example", "A", "through-tor"])] if problem]
            self.stop(box)
            tried = 2 * len(rows) + comes_back
            self.say(f"- server behind Tor, {title}: **{tried - len(wrong)} of {tried}** right, it got {len(heard)} questions, "
                     f"**{len(packets)} packets** on the network card during {len(silent)} rows of Tor programs (expected 0)")
            if "certificate" in title and heard:
                wrong.append(f"the server got {len(heard)} questions")
            problems += [f"server behind Tor, {title}: {problem}" for problem in wrong + packets[:5]]

        self.behind_tor("right")
        box = self.tunnel("everything", lambda config: self.server_behind_tor(config).update(tls={"insecure": True}), trusted=None)
        wrong, packets = self.capture([["mail", "country.example", "tcp 443", "Tor, login a1B2"]], 3)
        self.stop(box)
        self.say(f"- planted fault, nobody looks at the certificate: {len(wrong)} rows wrong and {len(packets)} packets on the network card (expected both above 0)")
        return problems + ([] if wrong and packets else ["The planted fault was not found: nobody looks at the certificate"])

    def slow_answers(self):
        """The first one needs three round trips through Tor, each later one only one, because the connection stays open."""
        self.behind_tor("right", 1.3)
        box = self.tunnel("everything")
        wrong, times = [], []
        for name, expected in (("country.example", "real"), ("range.example", "real"), ("site.example", "fake")):
            started = time.monotonic()
            got = self.run("mail", "ask", ROUTER, name, "A")
            times.append(time.monotonic() - started)
            if got != expected or times[-1] > (4.5 if name == "country.example" else 2.6):
                wrong.append(f"{name} gave {got} after {times[-1]:.1f} s")
        self.stop(box)
        self.behind_tor("right")
        self.say(f"- a server 1.3 s behind Tor (there and back): answers after {', '.join(f'{seconds:.1f} s' for seconds in times)}")
        return [f"slow answers: {problem}" for problem in wrong]

    def no_answer(self):
        """Only the server behind Tor knows this kind of record, and nobody believes it. sing-box alone would say nothing."""
        box = self.tunnel("everything", trusted=None)
        started = time.monotonic()
        got = self.run("mail", "ask", ROUTER, "site.example", "TXT")
        seconds = time.monotonic() - started
        self.stop(box)
        self.say(f"- a question that nobody answers: \"{got}\" after {seconds:.1f} s (expected \"failed\", within 4 s)")
        return [] if got == "failed" and seconds < 4 else [f"a question that nobody answers: \"{got}\" after {seconds:.1f} s"]

    def closed_home(self):
        rows = [["mail", "192.168.1.9", "tcp 631", "refused"], ["mail", "printer.lan", "tcp 631", "no address"], ["mail", "192.168.1.77", "tcp 631", "direct"]]
        questions = [["mail", name, kind, "not there"] for name, kind in (("printer", "A"), ("printer.lan", "A"), ("9.1.168.192.in-addr.arpa", "PTR"))]
        box = self.tunnel("home-closed")
        before = len(self.log.read_text().splitlines())
        wrong = [problem for row in rows if (problem := self.connection(row, 3))]
        wrong += [f"{name} {kind} gave {got}" for program, name, kind, expected in questions if (got := self.run(program, "ask", ROUTER, name, kind)) != expected]
        heard = [line for line in self.log.read_text().splitlines()[before:] if line.startswith("asked network")]
        self.stop(box)
        self.say(f"- closed home network: **{len(rows) + len(questions) - len(wrong)} of {len(rows) + len(questions)}** answers right, the router heard {len(heard)} names (expected 0)")
        return [f"closed home network: {problem}" for problem in wrong + heard[:5]]

    def small_packets(self):
        """The system gives an adapter with such packets no IPv6 address, so the file has none. With one nothing starts."""
        box = self.tunnel("small-packets")
        wrong = [problem for problem in [self.connection(["mail", "site.example", "tcp 443", "Tor"], 3)] if problem]
        self.stop(box)
        try:
            self.stop(self.tunnel("small-packets", lambda config: config["inbounds"][0]["address"].append("fdfe:dcba:9876::1/126")))
            wrong.append("it also starts with an IPv6 address, so nobody needs the rule in the builder")
        except RuntimeError:
            pass
        self.say(f"- packets of 1000 bytes: **{2 - len(wrong)} of 2** right")
        return [f"small packets: {problem}" for problem in wrong]

    def everything(self):
        self.build()
        time.sleep(2)
        problems = self.table("everything", 3) + self.table("everything-some-apps", 4)
        problems += self.fault("the way of the Tor program is missing", lambda rule: rule.get("outbound") == "tor-app1" and "domain_suffix" not in rule,
                               lambda row: row[0] == "mail" and row[4].startswith("Tor") and "onion" not in row[1])
        problems += self.fault("packets without a program are not refused", lambda rule: rule.get("type") == "logical" and rule["action"] == "reject",
                               lambda row: row[0] == "nobody" and row[2].startswith("udp"))
        problems += self.fault("connections without a program do not go to Tor", lambda rule: rule.get("type") == "logical" and rule["action"] == "route",
                               lambda row: row[0] == "nobody" and row[2].startswith("tcp"))
        problems += self.bad_exit() + self.slow_answers() + self.no_answer()
        problems += self.programs() + self.onion_port() + self.closed_home() + self.small_packets()
        return problems + self.without_ipv6()  # the last one, because it switches IPv6 off in the system


def main(box, results):
    if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
        sys.exit("This changes network settings. It runs only on a throwaway machine.")
    pathlib.Path(results).mkdir(parents=True, exist_ok=True)
    WORK.mkdir(parents=True, exist_ok=True)
    lab = Lab(box, results)
    try:
        # The test programs run as nobody, who cannot read the folder of the repository.
        for file, place in ((__file__, LAB), (TUNNEL_TESTS / "routes.txt", LAB.parent.parent / "tests" / "OnionHop.Tests" / "Tunnel" / "routes.txt")):
            place.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(file, place)
        problems = lab.everything()
    except Exception as error:
        problems = [f"The lab broke off: {type(error).__name__}: {error}"]
    finally:
        for process in lab.running:
            if process.poll() is None:
                process.terminate()
    text = [f"## {'RED' if problems else 'GREEN'}: the real sing-box and routes.txt", *lab.lines, *(f"- WRONG {problem}" for problem in problems)]
    (lab.results / "result.md").write_text("\n".join(text) + "\n", encoding="utf-8")
    print("\n".join(text))


if __name__ == "__main__":
    command, *values = sys.argv[1:]
    if command == "serve":
        serve(*values)
    elif command == "ask":
        print(ask(*values))
    elif command == "attempt":
        print(attempt(values[0], values[1], int(values[2]), values[3]))
    elif command == "through-port":
        print(through_port(values[0], int(values[1])))
    elif command == "fire":
        print(fire(values[0], int(values[1])))
    elif command == "hang_up":
        print(hang_up(values[0], int(values[1])))
    else:
        main(command, *values)
