"""Second look at E4 and E5 on Linux. GitHub's machine only.

Part 1, 'only some apps' with the shared plan (oneplan.py): a source port that another program just used, IPv6,
and a kernel WireGuard connection beside the tunnel. Counted on the other end of the network card, by a word in the packet.
Part 2, a real Tor: the exit country is changed while programs that already have their way go on asking."""
import json
import os
import re
import shutil
import socket
import ssl
import subprocess
import sys
import threading
import time
import traceback
from pathlib import Path

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit(0)
sys.path.insert(0, str(Path(__file__).parent))

WIRE = Path("/tmp/e5/second-wire.json")
SERVER, DEAD = "203.0.113.50", "203.0.113.77"
SERVER6 = "2001:db8:5::50"
PEER = "203.0.113.60"


def sniff(card, out):
    """Everything that arrives at the outer end of the card: test packets by their word, WireGuard by its port, TCP starts by address."""
    wire = socket.socket(socket.AF_PACKET, socket.SOCK_DGRAM, socket.htons(3))
    wire.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 16 << 20)
    wire.bind((card, 0))
    wire.settimeout(0.3)
    counts, guard, packets, changed = {}, [], 0, True
    while True:
        try:
            packet, origin = wire.recvfrom(4096)
            if origin[2] == socket.PACKET_OUTGOING:
                continue
            packets += 1
            if packet[0] >> 4 == 4:
                protocol, body, target = packet[9], packet[(packet[0] & 15) * 4:], socket.inet_ntoa(packet[16:20])
            elif packet[0] >> 4 == 6:
                protocol, body, target = packet[6], packet[40:], socket.inet_ntop(socket.AF_INET6, packet[24:40])
            else:
                continue
            if protocol == 17:
                word = re.search(rb"LAB:([^:]+):", body)
                if word:
                    counts[word[1].decode()] = counts.get(word[1].decode(), 0) + 1
                    changed = True
                if int.from_bytes(body[2:4], "big") == 3478:
                    counts["stun " + target] = counts.get("stun " + target, 0) + 1
                    changed = True
                if int.from_bytes(body[2:4], "big") == 51820:
                    guard.append(round(time.time(), 2))
                    changed = True
            elif protocol == 6 and body[13] & 0x12 == 2:
                counts["tcp " + target] = counts.get("tcp " + target, 0) + 1
                changed = True
        except TimeoutError:
            pass
        if changed:
            Path(out + ".new").write_text(json.dumps({"counts": counts, "wireguard": guard, "packets": packets}))
            os.replace(out + ".new", out)
            changed = False


def stun(address):
    """The question "which address do you see?" (STUN), as a browser asks it before a video call."""
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as server:
        server.bind((address, 3478))
        while True:
            data, sender = server.recvfrom(2048)
            if data[:2] == b"\x00\x01":
                cookie = data[4:8]
                seen = bytes([0, 1]) + (sender[1] ^ 0x2112).to_bytes(2, "big") + bytes(a ^ b for a, b in zip(socket.inet_aton(sender[0]), cookie))
                server.sendto(b"\x01\x01\x00\x0c" + data[4:20] + b"\x00\x20\x00\x08" + seen, sender)


def answers():
    """A server that answers every datagram, from the address that was asked."""
    for last in (100, 101, 102, 103, 120, 121, 122, 123):
        threading.Thread(target=stun, args=(f"203.0.113.{last}",), daemon=True).start()

    def one(family, address):
        with socket.socket(family, socket.SOCK_DGRAM) as server:
            server.bind((address, 7001))
            while True:
                data, sender = server.recvfrom(2048)
                server.sendto(b"answer", sender)
    threading.Thread(target=one, args=(socket.AF_INET6, SERVER6), daemon=True).start()
    one(socket.AF_INET, SERVER)


if __name__ == "__main__" and sys.argv[1:2] == ["sniff"]:
    sniff(*sys.argv[2:4])
if __name__ == "__main__" and sys.argv[1:2] == ["answers"]:
    answers()

import linux  # noqa: E402
import oneplan  # noqa: E402
from linux import LAB, OUT, WORK, end, install, must, ns, run, say, sudo  # noqa: E402

SECTIONS, FAILED = [], {}


def write_result():
    (OUT / "result.md").write_text("# Second look at E4 and E5, Linux job\n\n" + "\n\n".join(SECTIONS), encoding="utf-8")


def table(title, rows):
    bad = sum(row[3] is False for row in rows)
    lines = [f"### {title}", "", f"{sum(row[3] is True for row in rows)} as expected, {bad} not, {sum(row[3] is None for row in rows)} written down.", "", "| Case | Expected | Seen | |", "|---|---|---|---|"]
    lines += [f"| {case} | {wanted} | {seen} | {'yes' if good else 'written down' if good is None else 'NO'} |" for case, wanted, seen, good in rows]
    SECTIONS.append("\n".join(lines) + "\n")
    write_result()


# ------------------------------------------------------------------ part 1

def as_me(program, *arguments):
    return ns("lab", "sudo", "-u", linux.ME, str(program), *map(str, arguments))


def plan(chosen, **more):
    config = oneplan.build({
        "system": "linux", "default": "direct", "epoch": 0, "interface": "OnionHop", "log": "/tmp/e5/second.log", "socks": 9250, "dns": "10.99.0.1",
        "engine": ["/opt/none/tor"], "apps": [{"regex": f"^{re.escape(str(chosen.parent))}/", "path": "tor", "login": "chosen"}], **more})
    return config


def wire():
    time.sleep(1.2)
    return json.loads(WIRE.read_text())


def only_some_apps():
    chosen, other = install("Chosen App", "Chosen"), install("Other App", "Other")
    sudo("ip", "-6", "addr", "add", "fd00:99::1/64", "dev", "lab0", "nodad")
    must(*ns("lab", "ip", "-6", "addr", "add", "fd00:99::2/64", "dev", "lab1", "nodad"))
    must(*ns("lab", "ip", "-6", "route", "add", "default", "via", "fd00:99::1"))
    sudo("ip", "route", "add", "local", "203.0.113.0/24", "dev", "lo")
    sudo("ip", "-6", "route", "add", "local", "2001:db8:5::/48", "dev", "lo")
    sudo("ip", "-6", "addr", "add", SERVER6 + "/128", "dev", "lo", "nodad")
    say("wireguard-tools:", sudo("apt-get", "install", "-y", "--no-install-recommends", "wireguard-tools", limit=200)[1][-120:].replace("\n", " "))
    as_root = ["sudo", "env", "ONIONHOP_DISPOSABLE_MACHINE=1", sys.executable, str(LAB / "second.py")]
    helpers = [subprocess.Popen([*as_root, "sniff", "lab0", str(WIRE)]), subprocess.Popen([*as_root, "answers"]),
               subprocess.Popen(ns("lab", "sudo", "-u", linux.ME, sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(OUT / "socks-second.jsonl")), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)]
    time.sleep(2)
    rows, first = [], [20000]

    def send(program, label, target, port, count=100, pause=300, start=None, family="udp4"):
        code, text = run(*as_me(program, "-udpports", family, target, port, start, count, pause, label), limit=60)
        return text.replace("\n", " ")[-120:]

    def reuse(name, server, server_port, second_target, second_port, pause, wanted, family="udp4", second=None):
        """Another program uses 100 ports, then the second program uses exactly the same ones."""
        start = first[0] = first[0] + 200
        label = f"c{start}"
        said = send(other, label + "a", server, server_port, start=start, pause=400, family=family)
        then = send(second or chosen, label + "b", second_target, second_port, start=start, pause=pause, family=family)
        jobs.append((name, label, said, then, wanted))

    # --- WireGuard: a server outside, a client in the computer with the tunnel
    guard_ready = guard_up()

    def guard(when, wanted):
        if not guard_ready:
            return
        run(*ns("lab", "ip", "link", "set", "labwg0", "down"))
        run(*ns("lab", "ip", "link", "set", "labwg0", "up"))
        began = time.time()
        time.sleep(1)
        code, text = run(*ns("lab", "ping", "-c", "20", "-i", "0.5", "-W", "1", "10.77.0.1"), limit=40)
        got = re.search(r"(\d+) received", text)
        got = int(got[1]) if got else 0
        seen = sum(stamp >= began for stamp in wire()["wireguard"])
        rows.append((f"Kernel WireGuard to a server outside, {when}", wanted, f"{got} of 20 pings through it answered, {seen} WireGuard packets outside", None if wanted == "written down" else (got > 10) == (wanted == "works")))

    try:
        guard("no tunnel yet", "works")
        for name, more, cure in (("the plan as it is", {}, False), ("without the last rule", {"test_unknown_open": True}, False), ("the plan and one more rule", {}, True)):
            config, jobs = plan(chosen, **more), []
            if cure:
                # A socket of the kernel is found, belongs to user 0 and has no program. A closed socket is not found at all.
                config["route"]["rules"].insert(-1, {"type": "logical", "mode": "and", "rules": [{"network": ["udp"], "user_id": [0]}, {"process_path_regex": ["."], "invert": True}], "action": "route", "outbound": "direct"})
            Path("/tmp/e5/second.log").unlink(missing_ok=True)
            linux.start_tunnel(config, "/tmp/e5/second.log", "second-" + name.replace(" ", "-"))
            time.sleep(1)
            if name == "the plan as it is":
                reuse("Chosen program on ports that another program just used with a server that answers, other target, socket stays open", SERVER, 7001, "203.0.113.151", 7002, 300, 0)
                reuse("the same, socket closed at once", SERVER, 7001, "203.0.113.152", 7002, 0, 0)
                reuse("the same, the first server never answers, socket stays open", DEAD, 7009, "203.0.113.153", 7002, 300, 0)
                reuse("the same, to the very same server and port as the other program, socket stays open", SERVER, 7001, SERVER, 7001, 300, None)
                reuse("the same over IPv6, other target", SERVER6, 7001, "2001:db8:5::151", 7002, 300, 0, "udp6")
                reuse("COUNTER TEST: a third program that may go out does the same", SERVER, 7001, "203.0.113.154", 7002, 300, 100, second=install("Third App", "Third"))
                for title, program, label, pause, wanted in (("Chosen program, IPv6, 50 UDP sockets that stay open", chosen, "v6open", 300, 0), ("Chosen program, IPv6, 50 UDP sockets closed at once", chosen, "v6close", 0, 0),
                                                             ("COUNTER TEST: other program, IPv6, 50 UDP sockets that stay open", other, "v6other", 300, 50)):
                    jobs.append((title, label, "", send(program, label + "b", "2001:db8:5::160", 7002, 50, pause, 31000, "udp6"), wanted))
                for title, program, target, wanted in (("Chosen program, IPv6, TCP", chosen, "2001:db8:5::171", False), ("COUNTER TEST: other program, IPv6, TCP", other, "2001:db8:5::172", True)):
                    run(*as_me(program, target, "8001"), limit=40)
                    count = wire()["counts"].get("tcp " + target, 0)
                    rows.append((title, "goes out" if wanted else "nothing outside", f"{count} connection starts outside", bool(count) == wanted))
            guard(name, {"the plan as it is": "written down", "without the last rule": "works", "the plan and one more rule": "works"}[name])
            if name != "the plan as it is":
                open_ = name == "without the last rule"
                jobs.append((f"{'COUNTER TEST: c' if open_ else 'C'}hosen program, 50 sockets closed at once, {name}", "x" + str(int(open_)), "", send(chosen, f"x{int(open_)}b", "203.0.113.161", 7002, 50, 0, 32000), 50 if open_ else 0))
            if cure:
                code, text = run(*ns("lab", str(chosen), "-udpports", "udp4", "203.0.113.162", "7002", "33000", "50", "0", "rootb"), limit=60)
                jobs.append(("Chosen program started by root, 50 sockets closed at once, the plan and one more rule", "root", "", text[-120:], 0))
                for i in range(50):
                    run(*ns("lab", str(chosen), "-udpports", "udp4", "203.0.113.163", "7002", str(34000 + i), "1", "1", "endb"), limit=20)
                jobs.append(("Chosen program started by root 50 times, sends once and ends", "end", "", "50 starts", None))
            seen = wire()["counts"]
            for title, label, said, then, wanted in jobs:
                before = f"first program: {said}, {seen.get(label + 'a', 0)} outside; " if said else ""
                count = seen.get(label + "b", 0)
                rows.append((title, "written down" if wanted is None else f"{wanted} outside" if wanted == 0 else "goes out", f"{before}**{count}** outside, it said: {then}",
                             None if wanted is None else count == 0 if wanted == 0 else count > wanted * 0.8))
            linux.stop_tunnel()
            time.sleep(1)
            text = sudo("cat", "/tmp/e5/second.log", limit=60)[1]
            (OUT / f"rules-{name.replace(' ', '-')}.txt").write_text("\n".join(f"{n:6d} {line}" for line, n in sorted(tally(text).items(), key=lambda pair: -pair[1])[:60]))
        rows.append(("Packets that the capture saw in all", "more than 1000", str(wire()["packets"]), wire()["packets"] > 1000))
    finally:
        for helper in helpers:
            end(helper)
        table("Part 1: 'only some apps' with the shared plan, counted outside", rows)


def tally(text):
    counts = {}
    for line in text.splitlines():
        found = re.search(r"router: ((?:pre-)?match\[.*|found user id.*|failed to search process.*)", line)
        if found:
            counts[found[1][:220]] = counts.get(found[1][:220], 0) + 1
    return counts


def guard_up():
    """Keys are made here, stay in /tmp and are never printed."""
    folder = WORK / "wg"
    folder.mkdir(mode=0o700)
    if not shutil.which("wg"):
        say("no wg tool")
        return False
    for side in ("server", "client"):
        (folder / side).write_text(must("wg", "genkey"))
        (folder / f"{side}.pub").write_text(subprocess.run(["wg", "pubkey"], input=(folder / side).read_text(), capture_output=True, text=True, check=True).stdout.strip())
    try:
        must("sudo", "ip", "link", "add", "labwg1", "type", "wireguard")
        must("sudo", "wg", "set", "labwg1", "listen-port", "51820", "private-key", folder / "server", "peer", (folder / "client.pub").read_text(), "allowed-ips", "10.77.0.2/32")
        must("sudo", "ip", "addr", "add", "10.77.0.1/24", "dev", "labwg1")
        must("sudo", "ip", "link", "set", "labwg1", "up")
        must(*ns("lab", "ip", "link", "add", "labwg0", "type", "wireguard"))
        must(*ns("lab", "wg", "set", "labwg0", "private-key", str(folder / "client"), "peer", (folder / "server.pub").read_text(), "endpoint", f"{PEER}:51820", "allowed-ips", "10.77.0.0/24", "persistent-keepalive", "1"))
        must(*ns("lab", "ip", "addr", "add", "10.77.0.2/24", "dev", "labwg0"))
        must(*ns("lab", "ip", "link", "set", "labwg0", "up"))
        return True
    except RuntimeError as error:
        say("wireguard:", re.sub(r"[A-Za-z0-9+/]{42,44}=?", "<key>", str(error)))
        SECTIONS.append("WireGuard could not be set up.")
        return False


# ------------------------------------------------------------------ part 2

def field(event, key):
    found = re.search(rf'{key}=("(?:[^"\\]|\\.)*"|\S+)', event)
    return found[1].strip('"') if found else None


def exit_country(tor, login, timeout=25):
    """Country of the last relay of the circuit that carried one connection with this login (as in E4)."""
    import e4lab
    c, before = tor.ctl, len(tor.ctl.events)
    try:
        conn = e4lab.socks_open(tor.socks, "check.torproject.org", 443, login, "x", timeout)
    except (OSError, e4lab.SocksError) as error:
        return None, str(error)[:60]
    event = c.wait_event(lambda x: x.startswith("STREAM ") and " SUCCEEDED " in x and field(x, "SOCKS_USERNAME") == login, 5, before)
    conn.close()
    if not event:
        return None, "no event"
    number = event[1].split()[3]
    for line in (c.info("circuit-status") or "").splitlines():
        if line.startswith(number + " "):
            relays = re.findall(r"\$([0-9A-F]{40})", line)
            found = re.search(r"\nr \S+ \S+ (?:\S+ )?\S+ \S+ (\d+\.\d+\.\d+\.\d+)", "\n" + (c.info("ns/id/" + relays[-1]) or ""))
            kind = re.search(r"PURPOSE=(\S+)", line)
            return (c.info("ip-to-country/" + found[1]) if found else "?"), kind[1] if kind else "?"
    return None, "circuit gone"


def paired(tor):
    return len(re.findall(r"PURPOSE=CONFLUX_LINKED", tor.ctl.info("circuit-status") or ""))


def start(name, lines, folder):
    import e4lab
    data = WORK / f"second-{name}"
    data.mkdir(mode=0o700)
    tor = e4lab.Tor(name, str(folder), str(data), lines)
    if not tor.control():
        raise RuntimeError(f"Tor {name} did not start: {tor.warnings()}")
    tor.network_on()
    if tor.wait_done(120) is None:
        raise RuntimeError(f"Tor {name}: no 100 %")
    tor.socks = tor.socks_port()
    return tor


def race(name, lines, folder, rounds, out):
    """The programs that already had a way keep their login. That is the case of the product: one login per app."""
    try:
        tor = start(name, lines, folder)
        gaps = (0, 0.5, 1, 2, 3)
        for j in range(5):
            exit_country(tor, f"app{j}")
        count = {who: {"right": 0, "wrong": 0, "none": 0, "late": [], "how": {}} for who in ("old", "new")}
        for i in range(rounds):
            country = ("de", "nl", "us", "fr")[i % 4]
            code, _ = tor.ctl.cmd(f"SETCONF ExitNodes={{{country}}} StrictNodes=1")
            got = []

            def ask(who, login, gap):
                time.sleep(gap)
                got.append((who, gap, *exit_country(tor, login)))
            asks = [threading.Thread(target=ask, args=(who, f"app{j}" if who == "old" else f"n{i}-{j}", gap)) for j, gap in enumerate(gaps) for who in ("old", "new")]
            [t.start() for t in asks]
            [t.join() for t in asks]
            for who, gap, seen, how in got:
                entry = count[who]
                entry["right" if seen == country else "none" if seen is None else "wrong"] += 1
                if seen != country:
                    entry["late"].append(gap)
                    entry["how"][how] = entry["how"].get(how, 0) + 1
            time.sleep(0.3)
        tor.ctl.cmd("RESETCONF ExitNodes StrictNodes")
        after = [exit_country(tor, f"app{j}")[0] for j in range(5)]
        out[name] = {"count": count, "after": after, "conflux": tor.ctl.conf("ConfluxEnabled"), "paired": paired(tor)}
        if name == "off-1":
            before = tor.ctl.conf("ConfluxEnabled"), paired(tor)
            answer = tor.ctl.cmd("RESETCONF ConfluxEnabled")[0]
            value = tor.ctl.conf("ConfluxEnabled")
            most, until = 0, time.time() + 75
            while time.time() < until:
                most = max(most, paired(tor))
                time.sleep(3)
            out["reset"] = {"before": before, "answer": answer, "value after": value, "most paired circuits in 75 s": most}
        tor.stop()
    except Exception as error:
        traceback.print_exc()
        out[name] = {"error": f"{type(error).__name__}: {error}"[:300]}


def speed(folder, out):
    """The same file, 3 MB of it, again and again over a new circuit, once with and once without paired circuits, in turns."""
    import e4lab
    host, path = "dist.torproject.org", "/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz"
    try:
        tors = {"on": start("speed-on", [], folder), "off": start("speed-off", ["ConfluxEnabled 0"], folder)}
        time.sleep(15)
        for i in range(10):
            for way in (("on", "off") if i % 2 else ("off", "on")):
                began = time.time()
                try:
                    raw = e4lab.socks_open(tors[way].socks, host, 443, f"speed{i}", "x", 40)
                    with ssl.create_default_context().wrap_socket(raw, server_hostname=host) as conn:
                        conn.sendall(f"GET {path} HTTP/1.1\r\nHost: {host}\r\nRange: bytes=0-2999999\r\nConnection: close\r\n\r\n".encode())
                        size, first = 0, None
                        while time.time() - began < 60:
                            part = conn.recv(65536)
                            if not part:
                                break
                            first = first or time.time() - began
                            size += len(part)
                    out[way].append((size, round(first or 0, 2), round(time.time() - began, 2)))
                except (OSError, e4lab.SocksError) as error:
                    out[way].append((0, 0, str(error)[:60]))
        out["paired"] = {way: paired(tor) for way, tor in tors.items()}
        [tor.stop() for tor in tors.values()]
    except Exception as error:
        traceback.print_exc()
        out["error"] = f"{type(error).__name__}: {error}"[:300]


def real_tor():
    folder = WORK / "second-tor"
    shutil.copytree(WORK / "tor/tor", folder)
    for name in ("geoip", "geoip6"):
        shutil.copy2(WORK / "tor/data" / name, folder)
    out, fast = {}, {"on": [], "off": []}
    jobs = [threading.Thread(target=race, args=(name, lines, folder, 14, out)) for name, lines in
            (("off-1", ["ConfluxEnabled 0"]), ("off-2", ["ConfluxEnabled 0"]), ("off-3", ["ConfluxEnabled 0"]), ("on-1", []), ("on-2", []))]
    [t.start() for t in jobs]
    [t.join() for t in jobs]
    rows = []
    for name in sorted(out):
        entry = out[name]
        if "error" in entry:
            rows.append((name, "", entry["error"], False))
        elif name == "reset":
            rows.append(("`RESETCONF ConfluxEnabled` while the torrc says `ConfluxEnabled 0`", "written down", ", ".join(f"{k}: {v}" for k, v in entry.items()), None))
        else:
            off = name.startswith("off")
            for who, title in (("old", "logins that already had a way"), ("new", "new logins")):
                c = entry["count"][who]
                rows.append((f"{name}: {'`ConfluxEnabled 0` in the torrc' if off else 'COUNTER TEST: Conflux on'}, 14 changes, {title}, 0 to 3 s after the change", "all in the new country" if off else "some are not",
                             f"right {c['right']}, wrong {c['wrong']}, no connection {c['none']}; at {sorted(c['late'])} s, {c['how']}", c["wrong"] == 0 and c["right"] > 0 if off else None))
            rows.append((f"{name}: back to automatic", "works", f"{entry['after']}; ConfluxEnabled {entry['conflux']}, paired circuits {entry['paired']}", None not in entry["after"]))
    table("Part 2: another exit country while programs go on asking", rows)
    speed(folder, fast)
    lines = []
    for way in ("on", "off"):
        good = sorted(size / 1e6 / (total - first) for size, first, total in fast[way] if isinstance(total, float) and size > 2_900_000 and total > first)
        wait = sorted(first for size, first, total in fast[way] if size > 2_900_000)
        lines.append((f"Conflux {way}: 10 times 3 MB, a new login each time, in turns with the other Tor", "written down",
                      f"complete {len(good)}; MB per second middle {good[len(good) // 2]:.2f}, lowest {good[0]:.2f}, highest {good[-1]:.2f}; first byte middle {wait[len(wait) // 2]:.2f} s" if good else f"none complete: {fast[way][:3]}", None))
    lines.append(("Paired circuits at the end", "only with Conflux on", f"{fast.get('paired')} {fast.get('error', '')}", None))
    table("Part 2: what `ConfluxEnabled 0` costs", lines)
    (OUT / "second-tor.json").write_text(json.dumps({"race": out, "speed": fast}, indent=1))


def main():
    WORK.mkdir(mode=0o755)
    threads, failed = linux.in_parallel(tor=linux.get_tor, singbox=linux.get_singbox, program=linux.build_program)
    linux.make_networks()
    for name in threads:
        threads[name].join(330)
    if failed:
        SECTIONS.append("Preparation failed: " + json.dumps(failed))
    write_result()

    def guarded(name, job):
        try:
            job()
        except Exception:
            traceback.print_exc()
            SECTIONS.append(f"{name} stopped: " + traceback.format_exc()[-800:])
            write_result()
    second = threading.Thread(target=guarded, args=("Part 2", real_tor), daemon=True)
    second.start()
    guarded("Part 1", only_some_apps)
    linux.stop_tunnel()
    second.join(1000)
    write_result()
    say("all done")
    os._exit(0)


if __name__ == "__main__":
    main()
