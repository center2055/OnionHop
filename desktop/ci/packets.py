"""Reads what went over the real network adapter: packets.py <capture.pcapng> <marks.txt> <times.txt> <result.txt> [IPv6]

A line of the marks is "never", "must" or "known", then a name or an address, then what it stands for. "Known" can be there
or not, so it is counted and not judged. The result says for each one how many packets had it. It never says
anything about other packets, because they belong to the machine.

A line of the times is a time in milliseconds, "in" or "out", then what begins there. From "in" on no packet of
tunnel-sender.ps1 may be here, from "out" on they may. The last word names what this machine cannot send at all."""
import ipaddress
import struct
import sys

SENDER = {
    "a new connection": ipaddress.ip_address("192.0.2.250"),
    "UDP": ipaddress.ip_address("198.51.100.250"),
    "IPv6": ipaddress.ip_address("2001:db8:77::fa"),
    "a name": b"onionhopsender",
}


def packets(data):
    """Of every packet the time in milliseconds and the content, from the head of IP on."""
    at, links = 0, []
    while at + 12 <= len(data):
        kind, length = struct.unpack_from("<II", data, at)
        if length < 12:
            break
        if kind == 0x0A0D0D0A:
            links = []
        elif kind == 1:
            links.append((struct.unpack_from("<H", data, at + 8)[0], ticks(data[at + 16:at + length - 4])))
        elif kind == 6:
            card, high, low, size = struct.unpack_from("<IIII", data, at + 8)
            raw = data[at + 28:at + 28 + size]
            link, per_millisecond = links[card]
            time = ((high << 32) + low) / per_millisecond
            if link != 1:
                yield time, raw
            elif raw[12:14] in (b"\x08\x00", b"\x86\xdd"):
                yield time, raw[14:]
        at += length


def ticks(options):
    """How many units of time of this adapter make a millisecond. Without an option it counts microseconds."""
    at = 0
    while at + 4 <= len(options):
        code, size = struct.unpack_from("<HH", options, at)
        if code == 9:
            power = options[at + 4]
            return (2 ** (power & 127) if power & 128 else 10 ** power) / 1000
        at += 4 + (size + 3) // 4 * 4
    return 1000


def target(packet):
    if len(packet) >= 20 and packet[0] >> 4 == 4:
        return ipaddress.ip_address(packet[16:20])
    if len(packet) >= 40 and packet[0] >> 4 == 6:
        return ipaddress.ip_address(packet[24:40])
    return None


def of_sender(times, sent):
    """One line for each part of the time: whether the sender was silent when it had to be, and else what was heard and when."""
    ends = [begin for begin, _, _ in times[1:]] + [float("inf")]
    for (begin, rule, what), end in zip(times, ends):
        heard = []
        for kind, moments in sent.items():
            seconds = [(moment - begin) / 1000 for moment in moments if begin <= moment < end]
            if seconds:
                heard.append(f"{len(seconds)} of {kind} after {seconds[0]:.1f} to {seconds[-1]:.1f} s")
        verdict = "     " if rule == "out" else "WRONG" if heard else "ok   "
        yield f"{verdict} sender {'in Tor' if rule == 'in' else 'outside'}, {what}: {', '.join(heard) or 'nothing'}\n"

    if not times:
        return

    # Else its silence would say nothing.
    first = next((begin for begin, rule, _ in times if rule == "in"), 0)
    missing = [kind for kind, moments in sent.items() if not any(moment < first for moment in moments)]
    yield f"{'WRONG' if missing else 'ok   '} the sender was heard before the first tunnel{': not ' + ', '.join(missing) if missing else ''}\n"


def main():
    capture, marks, moments, result, *cannot = sys.argv[1:]
    with open(moments, encoding="utf-8-sig") as file:
        times = [(float(at), rule, what) for at, rule, what in (line.strip().split(" ", 2) for line in file if line.strip())]
    sent = {kind: [] for kind in SENDER if kind not in cannot}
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
    for time, packet in packets(data):
        total += 1
        to = target(packet)
        word = addresses.get(to)
        content = packet.lower()
        for kind in sent:
            of_it = SENDER[kind]
            if of_it == to or (isinstance(of_it, bytes) and of_it in content):
                sent[kind].append(time)
        for found in ([word] if word else []) + [name for text, name in names.items() if text in content]:
            seen[found] = seen.get(found, 0) + 1
    with open(result, "w", encoding="utf-8") as file:
        file.write(f"{total} packets were looked at.\n")
        for rule, word, what in wanted:
            count = seen.get(word, 0)
            verdict = "     " if rule == "known" else "ok   " if (count > 0) == (rule == "must") else "WRONG"
            file.write(f"{verdict} {count:4} packets, {rule}: {what}\n")
        file.writelines(of_sender(times, sent))


main()
