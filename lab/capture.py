"""Reads the capture of the real adapter back into text.
Usage: capture.py file.pcapng tokens.json out.json

Only packets that belong to the experiment are written: those that carry one of its made-up names
(in any protocol), those to its test addresses, and the fake address range. Everything else is only counted."""
import ipaddress
import json
import struct
import sys

DNS_PORTS = {53: "dns", 5353: "mdns", 5355: "llmnr", 137: "netbios"}


def blocks(path):
    with open(path, "rb") as f:
        data = f.read()
    at, end, links, res = 0, "<", [], []
    while at + 12 <= len(data):
        kind = struct.unpack_from("<I", data, at)[0]
        if kind == 0x0A0D0D0A:
            end = "<" if struct.unpack_from("<I", data, at + 8)[0] == 0x1A2B3C4D else ">"
            links, res = [], []
        length = struct.unpack_from(end + "I", data, at + 4)[0]
        if length < 12:
            break
        body = data[at + 8:at + length - 4]
        if kind == 1:
            links.append(struct.unpack_from(end + "H", body, 0)[0])
            r, i = 1e-6, 8
            while i + 4 <= len(body):
                code, n = struct.unpack_from(end + "HH", body, i)
                if code == 0:
                    break
                if code == 9:
                    v = body[i + 4]
                    r = 2.0 ** -(v & 127) if v & 128 else 10.0 ** -v
                i += 4 + (n + 3 & ~3)
            res.append(r)
        elif kind == 6:
            iface, hi, lo, cap, _ = struct.unpack_from(end + "IIIII", body, 0)
            r = res[iface] if iface < len(res) else 1e-6
            yield links[iface] if iface < len(links) else 1, ((hi << 32) | lo) * r, body[20:20 + cap]
        at += length


def packet(link, raw):
    """(source, target, protocol, source port, target port, content, tcp flags) or None"""
    if link == 1:
        if len(raw) < 14:
            return None
        kind, at = struct.unpack_from("!H", raw, 12)[0], 14
        while kind == 0x8100 and len(raw) >= at + 4:
            kind, at = struct.unpack_from("!H", raw, at + 2)[0], at + 4
        if kind not in (0x0800, 0x86DD):
            return None
        raw = raw[at:]
    if len(raw) < 20:
        return None
    version = raw[0] >> 4
    if version == 4:
        head = (raw[0] & 15) * 4
        proto, src, dst = raw[9], ipaddress.ip_address(raw[12:16]), ipaddress.ip_address(raw[16:20])
        total = struct.unpack_from("!H", raw, 2)[0] or len(raw)
        rest = raw[head:max(total, head)]
    elif version == 6 and len(raw) >= 40:
        proto, src, dst, rest = raw[6], ipaddress.ip_address(raw[8:24]), ipaddress.ip_address(raw[24:40]), raw[40:]
    else:
        return None
    if proto == 17 and len(rest) >= 8:
        s, d = struct.unpack_from("!HH", rest, 0)
        return src, dst, "udp", s, d, rest[8:], 0
    if proto == 6 and len(rest) >= 20:
        s, d = struct.unpack_from("!HH", rest, 0)
        return src, dst, "tcp", s, d, rest[(rest[12] >> 4) * 4:], rest[13]
    return src, dst, {1: "icmp", 58: "icmp6"}.get(proto, "ip%d" % proto), 0, 0, rest, 0


def question(d):
    try:
        i, labels = 12, []
        while d[i]:
            labels.append(d[i + 1:i + 1 + d[i]].decode("ascii", "replace"))
            i += d[i] + 1
        return ".".join(labels), struct.unpack_from("!H", d, i + 1)[0], bool(d[2] & 0x80)
    except (IndexError, struct.error):
        return None, None, None


def netbios(token):
    text = token.upper()[:15].ljust(15)
    return "".join(chr(65 + (ord(c) >> 4)) + chr(65 + (ord(c) & 15)) for c in text).encode()


def main():
    with open(sys.argv[2], encoding="utf-8-sig") as f:
        want = json.load(f)
    tokens = [(t, t.lower().encode()) for t in want["tokens"]]
    nb = [(t, netbios(t)[:20]) for t in want["tokens"]]
    addresses = {ipaddress.ip_address(a) for a in want["addresses"]}
    fake = [ipaddress.ip_network("198.18.0.0/15"), ipaddress.ip_network("fdfe:dcba:9800::/40"), ipaddress.ip_network("fd6f:6e69:6f6e::/48")]
    tunnel = [ipaddress.ip_network("172.19.0.0/30"), ipaddress.ip_network("198.19.255.0/30"), ipaddress.ip_network("fdfe:dcba:9876::/126")]
    events, seen, count, first, last, inside, icmp = [], set(), {}, None, None, 0, []
    for link, t, raw in blocks(sys.argv[1]):
        p = packet(link, raw)
        if p is None:
            continue
        src, dst, proto, sp, dp, content, flags = p
        if any(src in n or dst in n for n in tunnel if n.version == src.version):
            inside += 1        # a packet on the tunnel's own adapter, not on the real one
            if proto in ("icmp", "icmp6") and len(icmp) < 400:
                icmp.append({"t": round(t, 3), "src": str(src), "dst": str(dst), "type": content[0] if content else None, "code": content[1] if len(content) > 1 else None})
            continue
        first, last = first or t, t
        key = "%s/%s" % (proto, DNS_PORTS.get(dp) or DNS_PORTS.get(sp) or "other")
        count[key] = count.get(key, 0) + 1
        low = content.lower()
        hit = next((name for name, b in tokens if b in low), None) or next((name for name, b in nb if b in content), None)
        special = (dst in addresses or src in addresses or proto == "icmp"
                   or any(dst in n for n in fake if n.version == dst.version))
        if hit is None and not special:
            continue
        e = {"t": round(t, 3), "src": str(src), "dst": str(dst), "proto": proto, "sport": sp, "dport": dp, "token": hit, "len": len(content)}
        if proto == "tcp":
            e["syn"] = bool(flags & 2) and not flags & 16
            if hit is not None and content[:4] in (b"GET ", b"HTTP"):
                e["http"] = content[:40].split(b"\r")[0].decode("ascii", "replace")
        if proto == "udp" and (dp in DNS_PORTS or sp in DNS_PORTS):
            name, kind, response = question(content)
            if hit is not None:
                e["name"], e["type"], e["response"] = name, kind, response
        # the same packet is written once per layer of the adapter
        same = (e["src"], e["dst"], proto, sp, dp, bytes(content), flags, round(t, 2))
        if same in seen:
            continue
        seen.add(same)
        events.append(e)
    with open(sys.argv[3], "w", encoding="utf-8") as f:
        json.dump({"first": first, "last": last, "insideTunnelAdapter": inside, "tunnelIcmp": icmp, "packets": count, "events": events}, f)


main()
