"""The few parts of the DNS wire format that the lab needs."""
import socket
import struct

TYPES = {"A": 1, "NS": 2, "SOA": 6, "PTR": 12, "MX": 15, "TXT": 16, "AAAA": 28, "SRV": 33, "SVCB": 64, "HTTPS": 65}
NAMES = {v: k for k, v in TYPES.items()}
RCODES = {0: "NOERROR", 1: "FORMERR", 2: "SERVFAIL", 3: "NXDOMAIN", 4: "NOTIMP", 5: "REFUSED"}


def pack_name(name):
    out = b""
    for label in name.rstrip(".").split("."):
        if label:
            raw = label.encode("ascii", "replace")
            out += bytes([len(raw)]) + raw
    return out + b"\0"


def read_name(data, pos):
    labels, end, hops = [], None, 0
    while True:
        size = data[pos]
        if size & 0xC0 == 0xC0:
            if end is None:
                end = pos + 2
            pos = (size & 0x3F) << 8 | data[pos + 1]
            hops += 1
            if hops > 20:
                raise ValueError("loop")
            continue
        pos += 1
        if size == 0:
            break
        labels.append(data[pos:pos + size].decode("ascii", "replace"))
        pos += size
    return ".".join(labels), end if end is not None else pos


def query(name, qtype, ident=0x1234):
    return struct.pack("!HHHHHH", ident, 0x0100, 1, 0, 0, 0) + pack_name(name) + struct.pack("!HH", TYPES.get(qtype, qtype), 1)


def question(data):
    name, pos = read_name(data, 12)
    qtype = struct.unpack("!H", data[pos:pos + 2])[0]
    return name.lower(), NAMES.get(qtype, str(qtype)), pos + 4


def rdata(kind, value):
    if kind == "A":
        return socket.inet_aton(value)
    if kind == "AAAA":
        return socket.inet_pton(socket.AF_INET6, value)
    if kind == "TXT":
        raw = value.encode()
        return bytes([len(raw)]) + raw
    if kind == "SRV":
        return struct.pack("!HHH", 0, 5, 8080) + pack_name(value)
    if kind == "MX":
        return struct.pack("!H", 10) + pack_name(value)
    if kind == "PTR":
        return pack_name(value)
    if kind in ("HTTPS", "SVCB"):
        alpn = b"\x02h2"
        return struct.pack("!H", 1) + pack_name(value) + struct.pack("!HH", 1, len(alpn)) + alpn
    raise ValueError(kind)


def reply(data, records, rcode=0, ttl=300):
    """records: list of (type, value). A negative answer carries an SOA, so that it may be kept for a short time only."""
    name, _, end = question(data)
    soa = b""
    if not records:
        body = pack_name("ns.example") + pack_name("root.example") + struct.pack("!IIIII", 1, 60, 60, 60, 5)
        soa = pack_name("example") + struct.pack("!HHIH", 6, 1, 5, len(body)) + body
    head = data[:2] + struct.pack("!HHHHH", 0x8180 | rcode, 1, len(records), 1 if soa else 0, 0)
    out = head + data[12:end]
    for kind, value in records:
        raw = rdata(kind, value)
        out += b"\xc0\x0c" + struct.pack("!HHIH", TYPES[kind], 1, ttl, len(raw)) + raw
    return out + soa


def answers(data):
    """(rcode, [(type, ttl, text)])"""
    flags, qd, an = struct.unpack("!HHH", data[2:8])
    pos, out = 12, []
    for _ in range(qd):
        _, pos = read_name(data, pos)
        pos += 4
    for _ in range(an):
        _, pos = read_name(data, pos)
        rtype, _, ttl, size = struct.unpack("!HHIH", data[pos:pos + 10])
        pos += 10
        raw = data[pos:pos + size]
        kind = NAMES.get(rtype, str(rtype))
        if kind == "A":
            text = socket.inet_ntoa(raw)
        elif kind == "AAAA":
            text = socket.inet_ntop(socket.AF_INET6, raw)
        elif kind == "TXT":
            text = raw[1:].decode("ascii", "replace")
        elif kind == "SRV":
            text = read_name(data, pos + 6)[0]
        elif kind == "MX":
            text = read_name(data, pos + 2)[0]
        elif kind == "PTR":
            text = read_name(data, pos)[0]
        else:
            text = raw.hex()[:40]
        out.append((kind, ttl, text))
        pos += size
    return RCODES.get(flags & 15, str(flags & 15)), out
