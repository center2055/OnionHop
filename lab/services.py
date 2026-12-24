"""Outside: what the marker address, the printer and the router answer. Counts what arrives."""
import json, socket, threading, sys, time
log = open(sys.argv[1], "a", buffering=1)


def serve(port, fn):
    s = socket.socket(socket.AF_INET6, socket.SOCK_STREAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    s.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 0)
    s.bind(("::", port))
    s.listen(256)
    while True:
        c, a = s.accept()
        threading.Thread(target=fn, args=(c, a, port), daemon=True).start()


def hold(c, a, port):
    try:
        c.settimeout(600)
        while c.recv(4096):
            pass
    except OSError:
        pass
    c.close()


def web(c, a, port):
    try:
        c.settimeout(5)
        c.recv(4096)
        c.sendall(b"HTTP/1.0 200 OK\r\nContent-Length: 6\r\nConnection: close\r\n\r\nhello\n")
    except OSError:
        pass
    c.close()


def count(c, a, port):
    n, tag, end = 0, b"", "eof"
    try:
        c.settimeout(15)
        while True:
            d = c.recv(65536)
            if not d:
                break
            if len(tag) < 16:
                tag += d[:16 - len(tag)]
            n += len(d)
    except OSError as e:
        end = type(e).__name__
    log.write(json.dumps(dict(t=time.time(), tag=tag.decode("ascii", "replace").strip("."), bytes=n, end=end)) + "\n")
    c.close()


for p in (7002, 7005, 7006, 7012, 853):
    threading.Thread(target=serve, args=(p, hold), daemon=True).start()
for p in (8080, 7021):
    threading.Thread(target=serve, args=(p, web), daemon=True).start()
threading.Thread(target=serve, args=(7010, count), daemon=True).start()
u = socket.socket(socket.AF_INET6, socket.SOCK_DGRAM)
time.sleep(100000)
