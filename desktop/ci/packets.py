"""Reads what went over the real network adapter: packets.py <capture.pcapng> <marks.txt> <result.txt>

A line of the marks is "never", "must" or "known", then a name or an address, then what it stands for. "Known" is a gap that
nobody has closed yet, so it is counted and not judged. The result says for each one how many packets had it. It never says
anything about other packets, because they belong to the machine."""
import ipaddress
import struct
import sys


def packets(data):
    """The content of every packet, from the head of IP on."""
    at, links = 0, []
    while at + 12 <= len(data):
        kind, length = struct.unpack_from("<II", data, at)
        if length < 12:
            break
        if kind == 0x0A0D0D0A:
            links = []
        elif kind == 1:
            links.append(struct.unpack_from("<H", data, at + 8)[0])
        elif kind == 6:
            card, _, _, size = struct.unpack_from("<IIII", data, at + 8)
            raw = data[at + 28:at + 28 + size]
            if links[card] != 1:
                yield raw
            elif raw[12:14] in (b"\x08\x00", b"\x86\xdd"):
                yield raw[14:]
        at += length


def target(packet):
    if len(packet) >= 20 and packet[0] >> 4 == 4:
        return ipaddress.ip_address(packet[16:20])
    if len(packet) >= 40 and packet[0] >> 4 == 6:
        return ipaddress.ip_address(packet[24:40])
    return None


def main():
    capture, marks, result = sys.argv[1:]
    with open(marks, encoding="utf-8-sig") as file:
        wanted = [line.strip().split(" ", 2) for line in file if line.strip()]
    names, addresses, seen, total = {}, {}, {}, 0
    for _, word, _ in wanted:
        try:
            addresses[ipaddress.ip_address(word)] = word
        except ValueError:
            names[word.lower().encode()] = word
    with open(capture, "rb") as file:
        data = file.read()
    for packet in packets(data):
        total += 1
        word = addresses.get(target(packet))
        content = packet.lower()
        for found in ([word] if word else []) + [name for text, name in names.items() if text in content]:
            seen[found] = seen.get(found, 0) + 1
    with open(result, "w", encoding="utf-8") as file:
        file.write(f"{total} packets were looked at.\n")
        for rule, word, what in wanted:
            count = seen.get(word, 0)
            verdict = "     " if rule == "known" else "ok   " if (count > 0) == (rule == "must") else "WRONG"
            file.write(f"{verdict} {count:4} packets, {rule}: {what}\n")


main()
