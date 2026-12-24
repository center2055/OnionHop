"""probe.py proto dst port count timeout dev src mark data: sends a few packets and prints what the program noticed."""
import errno, socket, sys, time
proto, dst, port, n, timeout, dev, src, mark, data = sys.argv[1:10]
port, n, timeout, mark = int(port), int(n), float(timeout), int(mark)
fam = socket.AF_INET6 if ":" in dst else socket.AF_INET
scope = 0
if "%" in dst:
    dst, name = dst.split("%")
    scope = socket.if_nametoindex(name)
target = (dst, port, 0, scope) if fam == socket.AF_INET6 else (dst, port)
if data.startswith("dns:"):
    q = b"\x12\x34\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + b"".join(
        bytes([len(p)]) + p.encode() for p in data[4:].split(".")) + b"\x00\x00\x01\x00\x01"
    payload = q if proto == "udp" else len(q).to_bytes(2, "big") + q
else:
    payload = data.encode()
seen = []
for i in range(n):
    s = socket.socket(fam, socket.SOCK_DGRAM if proto == "udp" else socket.SOCK_STREAM)
    s.settimeout(timeout)
    t = time.time()
    try:
        if dev != "-":
            s.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, dev.encode())
        if mark:
            s.setsockopt(socket.SOL_SOCKET, socket.SO_MARK, mark)
        if src != "-":
            s.bind((src, 0))
        s.connect(target)
        s.send(payload)
        if data.startswith("dns:") or data.startswith("GET"):
            got = s.recv(2000)
            seen.append(f"answer {len(got)}")
        elif proto == "udp":
            time.sleep(0.05)
            s.send(payload)
            if data == "wait":
                s.recv(100)
            seen.append("sent")
        else:
            seen.append("connected")
    except socket.timeout:
        seen.append(f"timeout {time.time() - t:.1f}s")
    except OSError as e:
        seen.append(f"{errno.errorcode.get(e.errno, e.errno)} {1000 * (time.time() - t):.0f}ms")
    s.close()
print(", ".join(dict.fromkeys(seen)))
