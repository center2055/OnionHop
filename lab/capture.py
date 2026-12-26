"""Counts what left through the real adapter, second by second and phase by phase. Prints no addresses.

capture.py <capture.pcapng> <phases.jsonl> <owners.log> <own IPv4> <router> <dns server> <target.json>
"""
import collections
import ipaddress
import json
import re
import struct
import sys

capture, phase_file, owner_file, own4, router, dns_server, target = sys.argv[1:8]
MARKER4, MARKER6, FAKE6, HOLD = "203.0.113.77", "2001:db8:77::77", "fd6f:6e69:6f6e:9::77", "1.1.1.1"
OTHER_HOME = "192.168.77.77"
PORTS = {20001: "tcp4", 20002: "tcp4-bound", 20003: "udp4", 20004: "udp4-old", 20005: "udp4-bound", 20006: "tcp6",
         20007: "udp6", 20008: "tcp6-bound", 20009: "udp6-bound", 20010: "fake6", 20011: "lan-tcp", 20012: "lan-udp",
         20021: "wsl-tcp", 20022: "wsl-udp",
         20031: "gone", 20032: "open", 20033: "same open", 20034: "same gone", 20035: "tcp gone", 20036: "second target", 20037: "second target after a dead one",
         20038: "session of the bridge program", 20039: "dead first target", 20040: "port used again",
         20041: "TCP of the bridge program", 20042: "TCP from the same port", 20043: "TCP from a free port"}
NAME = re.compile(rb"[\x03\x04](raw|srv|bnd|sys|lan|wsl|idle|hold|gon|opn|sam|sag|reu|mix)\x0fonionhop-marker", re.I)
# The tunnel program and, only in the experiment, what GitHub's machine needs. Azure's two own addresses are asked by its
# guest agents with connections that are too short for the list of owners.
ALLOWED = re.compile(r"sing-box|Runner\.(Listener|Worker)|hosted-compute-agent|provjobd.*|WaAppAgent|WindowsAzureGuestAgent|WaSecAgentProv")
NAMES = {b"raw": "dns-raw", b"srv": "dns-server", b"bnd": "dns-server-bound", b"sys": "dns-system", b"lan": "lan-dns",
         b"wsl": "wsl-dns", b"idle": "hold-idle",
         b"gon": "question gone", b"opn": "question open", b"sam": "question same open", b"sag": "question same gone", b"reu": "question from a port used again",
         b"mix": "question as second target"}


def blocks(data):
    """Yields (time, link type, packet) from a pcapng file."""
    at, links, order = 0, [], "<"
    while at + 12 <= len(data):
        kind, size = struct.unpack_from(order + "II", data, at)
        if kind == 0x0A0D0D0A:
            order = "<" if data[at + 8:at + 12] == b"\x4d\x3c\x2b\x1a" else ">"
            size, links = struct.unpack_from(order + "I", data, at + 4)[0], []
        elif kind == 1:
            link, resolution, position = struct.unpack_from(order + "H", data, at + 8)[0], 1e-6, at + 16
            while position + 4 <= at + size - 4:
                code, length = struct.unpack_from(order + "HH", data, position)
                if code == 0:
                    break
                if code == 9:
                    value = data[position + 4]
                    resolution = 2.0 ** -(value & 127) if value & 128 else 10.0 ** -value
                position += 4 + (length + 3) // 4 * 4
            links.append((link, resolution))
        elif kind == 6:
            interface, high, low, captured = struct.unpack_from(order + "IIII", data, at + 8)
            link, resolution = links[interface]
            yield ((high << 32) | low) * resolution, link, data[at + 28:at + 28 + captured]
        if size < 12:
            break
        at += size


def look(packet):
    """(source, destination, protocol, source port, destination port, payload) or None."""
    kind, at = struct.unpack_from(">H", packet, 12)[0], 14
    if kind == 0x8100:
        kind, at = struct.unpack_from(">H", packet, 16)[0], 18
    if kind == 0x0800:
        header = (packet[at] & 15) * 4
        protocol = packet[at + 9]
        source, destination = (str(ipaddress.ip_address(packet[at + i:at + i + 4])) for i in (12, 16))
        at += header
    elif kind == 0x86DD:
        protocol = packet[at + 6]
        source, destination = (str(ipaddress.ip_address(packet[at + i:at + i + 16])) for i in (8, 24))
        at += 40
        if protocol == 0:   # hop by hop, used by multicast listener reports
            protocol, at = packet[at], at + (packet[at + 1] + 1) * 8
    else:
        return ("", "", {0x0806: "arp"}.get(kind, f"ethernet-{kind:04x}"), 0, 0, b"")
    if protocol in (6, 17) and len(packet) >= at + 4:
        ports = struct.unpack_from(">HH", packet, at)
    else:
        ports = (packet[at], packet[at + 1]) if len(packet) > at + 1 else (0, 0)
    return source, destination, {1: "icmp", 6: "tcp", 17: "udp", 58: "icmp6", 2: "igmp"}.get(protocol, str(protocol)), *ports, packet[at:]


phases = [json.loads(line) for line in open(phase_file, encoding="utf-8-sig") if line.strip()]
owners = collections.defaultdict(list)
for line in open(owner_file, encoding="utf-8"):
    time, kind, address, port, name = line.split()
    owners[kind, address, int(port)].append((float(time), name))


def owner(time, kind, address, port):
    """The program that had this address and port, or the port on all addresses, at this moment (give or take 0.3 s)."""
    for wanted in (address, "0.0.0.0", "::"):
        had = None
        for seen, name in owners.get((kind, wanted, port), ()):   # "-" means that the port is free again
            if name == "Idle" and had not in (None, "-"):
                continue   # closed by its program, Windows still answers for it
            if seen <= time + 0.3 and (name != "-" or seen < time - 0.3):
                had = name
        if had and had != "-":
            return had
    return "unknown"


def marker_kind(source, destination, protocol, to, payload):
    name = NAME.search(payload)
    if name and name[1].lower() in NAMES:
        return NAMES[name[1].lower()]
    if destination == HOLD and to == 53:
        return f"hold-{protocol}"
    if destination in (MARKER4, MARKER6, FAKE6, OTHER_HOME):
        if protocol in ("icmp", "icmp6"):
            return "ping4" if protocol == "icmp" else "ping6"
        return PORTS.get(to, f"marker-{protocol}-{to}")
    if destination == router and to in PORTS:
        return PORTS[to]
    if destination == router and to == 853:
        return f"lan-853-{protocol}"
    return None


seen, result = {}, {"phases": [], "events": []}
packets = []
for time, link, packet in blocks(open(capture, "rb").read()):
    if link != 1 or len(packet) < 34:
        continue
    # The two adapters (Hyper-V and the fast one behind it) and their edges report the same packet again.
    key = packet[:160]
    if key in seen and time - seen[key] < 0.02:
        continue
    seen[key] = time
    try:
        parts = look(packet)
    except (IndexError, struct.error):
        continue
    source, destination, protocol, port, to, payload = parts
    outgoing = protocol == "arp" or source == own4 or source.startswith(("fe80", "2001:db8", "fd6f", "fdfe")) or (source not in ("",) and NAME.search(payload) and to == 53)
    if source and not outgoing and destination in (MARKER4, MARKER6, FAKE6):
        outgoing = True   # a forwarded packet with another sender address counts too
    flags = "".join(letter for bit, letter in enumerate("FSRPA") if payload[13] >> bit & 1) if protocol == "tcp" and len(payload) > 13 else ""
    kind = marker_kind(source, destination, protocol, to, payload)
    if kind and source.startswith("172."):
        kind = None if source.startswith("172.19.") else kind + " (still inside the virtual switch)"
    size = len(payload) - (payload[12] >> 4) * 4 if protocol == "tcp" and len(payload) > 13 else len(payload)
    if kind and "R" in flags and size == 0:
        kind += " (empty reset)"
    packets.append((time, outgoing, protocol, port, to, destination, kind, source, f"{flags} {size} bytes of data" if protocol == "tcp" else flags))
packets.sort(key=lambda p: p[0])
flows = {}
for packet in packets:
    if packet[1] and packet[2] in ("tcp", "udp"):
        flows.setdefault((packet[2], packet[7], packet[3], packet[5], packet[4]), packet[0])


def summary(start, end):
    kinds, programs, others, total = collections.Counter(), collections.Counter(), collections.Counter(), [0, 0]
    closer, resets, azure, errors = [], 0, 0, collections.Counter()
    for time, outgoing, protocol, port, to, destination, kind, source, flags in packets:
        if not start <= time < end:
            continue
        total[0 if outgoing else 1] += 1
        if not outgoing and protocol == "icmp":
            errors[f"type {port} code {to}"] += 1
        if not outgoing:
            continue
        if kind:
            kinds[kind] += 1
        elif protocol in ("tcp", "udp"):
            name = owner(time, protocol, source, port)
            programs[name] += 1
            if not ALLOWED.fullmatch(name):
                where = "dns server" if destination == dns_server else "home network" if ipaddress.ip_address(destination).is_private or ipaddress.ip_address(destination).is_multicast else "internet"
                others[f"{name} {protocol} port {to} {where}"] += 1
                if flags in ("R 0 bytes of data", "RA 0 bytes of data"):
                    resets += 1
                elif name in ("unknown", "Idle") and to == 80 and destination in (dns_server, "169.254.169.254"):
                    azure += 1
                else:
                    closer.append(f"{name} {protocol} {to} {flags} at {time - start:.2f} s, connection first seen {time - flows[protocol, source, port, destination, to]:.1f} s earlier")
        else:
            others[f"{protocol} {port if protocol.startswith('icmp') else ''}".strip()] += 1
            if not (protocol == "arp" or protocol == "icmp6" and 133 <= port <= 137):
                closer.append(f"{protocol} {port} at {time - start:.2f} s")
    return {"out": total[0], "in": total[1], "marker": dict(kinds), "programs": dict(programs), "look closer": dict(others), "error messages that came in": dict(errors), "one by one": closer[:12],
            "strange": len(closer), "bare resets": resets, "short connections to Azure": azure}


for phase, following in zip(phases, phases[1:]):
    entry = {"name": phase["name"], "seconds": round(following["time"] - phase["time"], 1), **summary(phase["time"], following["time"])}
    if phase.get("seconds"):   # counted in steps of one second after the moment, for "tunnel program killed"
        entry["per second"] = [dict(collections.Counter(p[6] for p in packets if p[1] and p[6] and phase["time"] + s <= p[0] < phase["time"] + s + 1))
                               for s in range(min(12, int(following["time"] - phase["time"])))]
    if phase.get("since"):     # exact moment at which the block was set
        late = [(p[0] - phase["since"], p[6], p[8]) for p in packets if p[1] and p[6] and phase["since"] < p[0] < following["time"]]
        entry["marker packets after the change"] = len(late)
        entry["the last of them"] = [f"{kind} {flags} after {after * 1000:.0f} ms" for after, kind, flags in late[-6:]]
    result["phases"].append(entry)
result["packets"] = len(packets)
json.dump(result, open(target, "w", encoding="utf-8"), indent=1)
for entry in result["phases"]:
    print(json.dumps(entry))
