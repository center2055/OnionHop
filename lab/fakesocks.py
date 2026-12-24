"""Stands for Tor where no real one is needed: writes down what it is asked and answers a page for page.test."""
import json, socket, struct, sys, threading, time
log = open(sys.argv[1], "a", buffering=1)


def need(c, n):
    b = b""
    while len(b) < n:
        d = c.recv(n - len(b))
        if not d:
            raise OSError("closed")
        b += d
    return b


def client(c):
    try:
        c.settimeout(20)
        v, n = need(c, 2)
        need(c, n)
        c.sendall(b"\x05\x00")
        _, cmd, _, at = need(c, 4)
        if at == 1:
            host = socket.inet_ntoa(need(c, 4))
        elif at == 3:
            host = need(c, need(c, 1)[0]).decode()
        else:
            host = socket.inet_ntop(socket.AF_INET6, need(c, 16))
        port = struct.unpack("!H", need(c, 2))[0]
        log.write(json.dumps([time.time(), host, port]) + "\n")
        if host.endswith("page.test"):
            c.sendall(b"\x05\x00\x00\x01\x00\x00\x00\x00\x00\x00")
            c.recv(4096)
            c.sendall(b"HTTP/1.0 200 OK\r\nContent-Length: 9\r\nConnection: close\r\n\r\nthrough!\n")
        else:
            c.sendall(b"\x05\x04\x00\x01\x00\x00\x00\x00\x00\x00")
    except OSError:
        pass
    c.close()


s = socket.socket()
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 9050))
s.listen(256)
while True:
    threading.Thread(target=client, args=(s.accept()[0],), daemon=True).start()
