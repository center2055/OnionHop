"""The second program: sends to the marker address all the time, in every way a normal program can."""
import errno, fcntl, json, os, select, socket, struct, sys, time
router, logfile, slow = sys.argv[1], sys.argv[2], float(sys.argv[3])
M4, M6 = "198.51.100.77", "2001:db8:ffff::77"
log = open(logfile, "a", buffering=1)


def note(kind, result, t):
    log.write(json.dumps([round(t, 3), kind, result, round((time.time() - t) * 1000)]) + "\n")


def my_ip():
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        return socket.inet_ntoa(fcntl.ioctl(s.fileno(), 0x8915, struct.pack("256s", b"eth0"))[20:24])
    finally:
        s.close()


def udp(kind, dst, port, data, dev=False, src=False):
    t = time.time()
    s = socket.socket(socket.AF_INET6 if ":" in dst else socket.AF_INET, socket.SOCK_DGRAM)
    try:
        if dev:
            s.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, b"eth0")
        if src:
            s.bind((my_ip(), 0))
        s.sendto(data, (dst, port))
        r = "sent"
    except OSError as e:
        r = errno.errorcode.get(e.errno, str(e.errno))
    s.close()
    note(kind, r, t)


def question(name):
    return b"\x12\x34\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + b"".join(
        bytes([len(p)]) + p.encode() for p in name.split(".")) + b"\x00\x00\x01\x00\x01"


pending = {}


def tcp(kind, dst, port, dev=False):
    t = time.time()
    s = socket.socket(socket.AF_INET6 if ":" in dst else socket.AF_INET, socket.SOCK_STREAM)
    s.setblocking(False)
    try:
        if dev:
            s.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, b"eth0")
        s.connect((dst, port))
    except BlockingIOError:
        pending[s] = (kind, t)
        return
    except OSError as e:
        note(kind, errno.errorcode.get(e.errno, str(e.errno)), t)
    s.close()


old = None
try:
    old = socket.create_connection((M4, 7005), 3)
    old.setblocking(False)
    note("old", "connected", time.time())
except OSError as e:
    note("old", "no connection " + str(e), time.time())
seq = 0
while True:
    seq += 1
    d = f"m{seq}".encode()
    udp("udp4", M4, 7001, d)
    udp("udp4-device", M4, 7003, d, dev=True)
    udp("udp4-source", M4, 7004, d, src=True)
    udp("udp6", M6, 7011, d)
    udp("udp6-device", M6, 7013, d, dev=True)
    udp("dns", router, 53, question(f"p{seq}.marker.test"))
    udp("dns-device", router, 53, question(f"d{seq}.marker.test"), dev=True)
    tcp("tcp4", M4, 7002)
    tcp("tcp4-device", M4, 7006, dev=True)
    tcp("tcp6", M6, 7012)
    if old:
        try:
            old.send(b"still here")
        except BlockingIOError:
            pass
        except OSError as e:
            note("old", errno.errorcode.get(e.errno, str(e.errno)), time.time())
            old = None
    end = time.time() + (0.1 if os.path.exists(logfile + ".fast") else slow)
    while time.time() < end:
        ready = select.select([], list(pending), [], max(0, end - time.time()))[1] if pending else (time.sleep(max(0, end - time.time())) or [])
        for s in ready:
            kind, t = pending.pop(s)
            e = s.getsockopt(socket.SOL_SOCKET, socket.SO_ERROR)
            note(kind, errno.errorcode.get(e, str(e)) if e else "connected", t)
            s.close()
        for s in [s for s, (k, t) in pending.items() if time.time() - t > 1.5]:
            kind, t = pending.pop(s)
            note(kind, "timeout", t)
            s.close()
