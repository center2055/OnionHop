"""The other sides of the lab. Every role writes one JSON line per event.

  home  <log> [forward]   DNS servers and the printer of the home network
  inet  <log>             the internet: every address answers with "WAY=direct"
  tor   <log> <port>      a SOCKS server in the place of Tor: writes down names and logins, lets nothing out
"""
import json
import os
import socket
import struct
import sys
import threading
import time

import dnsmini
import zone

LOG = open(sys.argv[2], "a", buffering=1)
LOCK = threading.Lock()


def log(**fields):
    with LOCK:
        LOG.write(json.dumps({"t": round(time.time(), 3), **fields}) + "\n")


def spawn(target, *args):
    threading.Thread(target=target, args=args, daemon=True).start()


def bind(kind, address, port):
    family = socket.AF_INET6 if ":" in address else socket.AF_INET
    sock = socket.socket(family, kind)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    if family == socket.AF_INET6:
        sock.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 1)
    if "%" in address:
        host, scope = address.split("%")
        target = (host, port, 0, socket.if_nametoindex(scope))
    else:
        target = (address, port)
    for _ in range(50):
        try:
            sock.bind(target)
            return sock
        except OSError:
            time.sleep(0.1)
    sock.bind(target)
    return sock


# --- DNS -------------------------------------------------------------------------------------------------

FORWARD = False


def dns_answer(data, pool, how, peer):
    name, qtype, _ = dnsmini.question(data)
    log(what="dns", pool=pool, how=how, src=peer, name=name, type=qtype)
    if FORWARD and not name.endswith(".example") and "." in name and not name.endswith(zone.HOME):
        for server in ("1.1.1.1", "8.8.8.8"):
            try:
                out = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                out.settimeout(3)
                out.sendto(data, (server, 53))
                return out.recv(4096)
            except OSError:
                continue
    while pool == "tor" and os.path.exists(LOG.name + ".hang"):  # also on a connection that was open before
        time.sleep(0.1)
    if (pool == "tor" and ".slow." in name) or (pool != "tor" and ".slownet." in name):
        time.sleep(4)
    rcode, records = zone.lookup(name, qtype, pool)
    return dnsmini.reply(data, records, rcode)


def dns_udp(address, pool, port=53):
    sock = bind(socket.SOCK_DGRAM, address, port)

    def one(data, peer):
        try:
            sock.sendto(dns_answer(data, pool, "udp", peer[0]), peer)
        except Exception as ex:
            log(what="error", where="dns_udp", text=str(ex))

    while True:
        data, peer = sock.recvfrom(4096)
        spawn(one, data, peer)


def dns_stream(conn, pool, how, peer):
    lock = threading.Lock()

    def one(data):
        try:
            answer = dns_answer(data, pool, how, peer)
            with lock:
                conn.sendall(struct.pack("!H", len(answer)) + answer)
        except OSError:
            pass

    try:
        while True:
            head = receive(conn, 2)
            if not head:
                return
            spawn(one, receive(conn, struct.unpack("!H", head)[0]))
    except OSError:
        pass


def dns_tcp(address, pool):
    server = bind(socket.SOCK_STREAM, address, 53)
    server.listen(64)
    while True:
        conn, peer = server.accept()
        spawn(dns_stream, conn, pool, "tcp", peer[0])


def mdns(interface):
    """Answers questions for mprn*.local the way a printer does."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("224.0.0.251", 5353))
    member = struct.pack("4s4si", socket.inet_aton("224.0.0.251"), socket.inet_aton("0.0.0.0"), socket.if_nametoindex(interface))
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, member)
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, member)
    while True:
        data, peer = sock.recvfrom(4096)
        try:
            if data[2] & 0x80:
                continue
            name, qtype, _ = dnsmini.question(data)
            log(what="mdns", src=peer[0], name=name, type=qtype)
            if name.startswith("mprn") and qtype == "A":
                answer = dnsmini.reply(data, [("A", zone.PRINTER)], 0, 120)
                out = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                out.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                out.bind((zone.PRINTER, 5353))
                out.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, member)
                out.sendto(answer, peer if peer[1] != 5353 else ("224.0.0.251", 5353))
                out.close()
        except Exception as ex:
            log(what="error", where="mdns", text=str(ex))


# --- plain servers ---------------------------------------------------------------------------------------

def receive(conn, size):
    data = b""
    while len(data) < size:
        part = conn.recv(size - len(data))
        if not part:
            return b""
        data += part
    return data


def answer_http(conn, text):
    body = (text + "\n").encode()
    conn.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" % len(body) + body)


def tcp(address, port, way):
    server = bind(socket.SOCK_STREAM, address, port)
    server.listen(128)

    def one(conn, peer):
        with conn:
            try:
                conn.settimeout(20)
                target = conn.getsockname()[0]
                if port == 7000:  # a server that speaks first, such as mail or SSH
                    conn.sendall(f"WAY={way} dst={target}\n".encode())
                    log(what="tcp", way=way, src=peer[0], dst=target, port=port, first="")
                    conn.recv(100)
                    return
                first = conn.recv(4096)
                log(what="tcp", way=way, src=peer[0], dst=target, port=port, first=first[:40].decode("latin1"))
                answer_http(conn, f"WAY={way} dst={target}")
            except OSError:
                pass

    while True:
        conn, peer = server.accept()
        spawn(one, conn, peer)


def udp_echo(family):
    """Answers from the address that was asked, whichever it is."""
    six = family == socket.AF_INET6
    sock = bind(socket.SOCK_DGRAM, "::" if six else "0.0.0.0", 9000)
    if six:
        sock.setsockopt(socket.IPPROTO_IPV6, 49, 1)  # IPV6_RECVPKTINFO
    else:
        sock.setsockopt(socket.IPPROTO_IP, 8, 1)  # IP_PKTINFO
    while True:
        data, extra, _, peer = sock.recvmsg(4096, 256)
        for level, kind, raw in extra:
            if six and kind == 50:
                target = socket.inet_ntop(socket.AF_INET6, raw[:16])
                back = [(level, kind, raw[:16] + struct.pack("i", 0))]
            elif not six and kind == 8:
                target = socket.inet_ntoa(raw[8:12])
                back = [(level, kind, struct.pack("i", 0) + raw[8:12] + raw[8:12])]
            else:
                continue
            log(what="udp", src=peer[0], dst=target, first=data[:60].decode("latin1"))
            try:
                sock.sendmsg([f"WAY=direct dst={target}".encode()], back, 0, peer)
            except OSError as ex:
                log(what="error", where="udp", text=str(ex))


# --- the place of Tor ------------------------------------------------------------------------------------

def socks(conn):
    try:
        while os.path.exists(sys.argv[2] + ".hang"):  # a Tor that is still connecting takes requests and does not answer
            time.sleep(0.1)
        conn.settimeout(30)
        _, count = receive(conn, 2)
        methods = receive(conn, count)
        user = ""
        if 2 in methods:
            conn.sendall(b"\x05\x02")
            _, size = receive(conn, 2)
            user = receive(conn, size).decode()
            receive(conn, receive(conn, 1)[0])
            conn.sendall(b"\x01\x00")
        else:
            conn.sendall(b"\x05\x00")
        _, command, _, kind = receive(conn, 4)
        if kind == 1:
            host, form = socket.inet_ntoa(receive(conn, 4)), "ip"
        elif kind == 4:
            host, form = socket.inet_ntop(socket.AF_INET6, receive(conn, 16)), "ip"
        else:
            host, form = receive(conn, receive(conn, 1)[0]).decode().lower(), "name"
        port = struct.unpack("!H", receive(conn, 2))[0]
        log(what="socks", command=command, user=user, host=host, form=form, port=port)
        if command != 1:
            conn.sendall(b"\x05\x07\x00\x01\0\0\0\0\0\0")
            return
        conn.sendall(b"\x05\x00\x00\x01\0\0\0\0\0\0")
        if port == 53:
            conn.settimeout(120)
            dns_stream(conn, "tor", "tor", user)
            return
        if port == 7000:
            conn.sendall(f"WAY=tor user={user} host={host}\n".encode())
            conn.recv(100)
            return
        first = conn.recv(4096)
        log(what="torweb", user=user, host=host, form=form, first=first[:200].decode("latin1"))
        answer_http(conn, f"WAY=tor user={user} host={host}")
    except (OSError, ValueError, TypeError):
        pass
    finally:
        conn.close()


def tor(port):
    server = bind(socket.SOCK_STREAM, "127.0.0.1", port)
    server.listen(256)
    log(what="ready")
    while True:
        conn, _ = server.accept()
        spawn(socks, conn)


role = sys.argv[1]
if role == "home":
    FORWARD = "forward" in sys.argv
    for address, pool in (("192.168.77.1", "net"), ("192.168.77.2", "net2"), ("192.168.88.1", "net3"), ("fd77::1", "net"), ("fe80::1%lan0", "netll")):
        spawn(dns_udp, address, pool)
        spawn(dns_tcp, address, pool)
    for address, way in ((zone.PRINTER, "home"), ("10.9.0.5", "homefar")):
        spawn(tcp, address, 80, way)
    spawn(mdns, "lan0")
elif role == "inet":
    for address in ("0.0.0.0", "::"):
        for port in (80, 443, 7000):
            spawn(tcp, address, port, "direct")
        spawn(dns_udp, address, "leak53")
        spawn(dns_tcp, address, "leak53")
    spawn(udp_echo, socket.AF_INET)
    spawn(udp_echo, socket.AF_INET6)
elif role == "tor":
    spawn(tor, int(sys.argv[3]))
log(what="started", role=role)
while True:
    time.sleep(3600)
