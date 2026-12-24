"""owner.py hold: keeps many UDP sockets open, as Snowflake or a game does (IPv6 sockets, any address).
owner.py send router: sends datagrams and questions; the first kind closes its socket at once, the second keeps it open."""
import resource, socket, sys, time

if sys.argv[1] == "hold":
    resource.setrlimit(resource.RLIMIT_NOFILE, (6000, 6000))
    keep = []
    for _ in range(4000):
        s = socket.socket(socket.AF_INET6, socket.SOCK_DGRAM)
        s.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 1)
        s.bind(("::", 0))
        keep.append(s)
    print("ready", flush=True)
    time.sleep(1000)

router = sys.argv[2]
keep = []


def send(data, to, close):
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.sendto(data, to)
    except OSError:
        pass
    if close:
        s.close()
    else:
        keep.append(s)


def question(name):
    return b"\x12\x34\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + b"".join(
        bytes([len(p)]) + p.encode() for p in name.split(".")) + b"\x00\x00\x01\x00\x01"


for i in range(300):
    for close, port, word in ((True, 7301, "gone"), (False, 7302, "open")):
        send(b"x", ("198.51.100.77", port), close)
        send(question(f"{word}{i}.marker.test"), (router, 53), close)
    time.sleep(0.02)
time.sleep(6)
