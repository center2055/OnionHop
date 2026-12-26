"""The test program. Copies of the Python program under other names run it, so sing-box sees different programs.
Prints one JSON object. Everything goes through the C library, as with other programs."""
import json
import os
import re
import socket
import ssl
import struct
import sys
import time

import dnsmini


def error_name(ex):
    if isinstance(ex, socket.gaierror):
        return {-2: "NONAME", -3: "AGAIN", -5: "NODATA"}.get(ex.errno, str(ex.errno))
    if isinstance(ex, TimeoutError):
        return "TIMEOUT"
    names = {101: "ENETUNREACH", 103: "ECONNABORTED", 104: "ECONNRESET", 111: "ECONNREFUSED", 113: "EHOSTUNREACH", 110: "TIMEOUT", 13: "EACCES", 1: "EPERM", 99: "EADDRNOTAVAIL", 22: "EINVAL"}
    return names.get(getattr(ex, "errno", None), type(ex).__name__)


def ms(since):
    return round((time.monotonic() - since) * 1000)


def find(name, port, kind):
    found = []
    for family, _, _, _, target in socket.getaddrinfo(name, port, type=kind):
        found.append((family, target))
    return found


def resolve(name):
    start = time.monotonic()
    try:
        return {"addrs": [t[0] for _, t in find(name, 80, socket.SOCK_STREAM)], "ms": ms(start)}
    except OSError as ex:
        return {"addrs": [], "err": error_name(ex), "ms": ms(start)}


def way_of(text):
    match = re.search(r"WAY=(\w+)", text)
    return match.group(1) if match else ""


def connect(targets, port, name, limit, first=None):
    tries = []
    for family, target in targets:
        start = time.monotonic()
        sock = socket.socket(family, socket.SOCK_STREAM)
        sock.settimeout(limit)
        one = {"addr": target[0]}
        tries.append(one)
        try:
            sock.connect(target)
            one["connect_ms"] = ms(start)
            if port != 7000:
                sock.sendall(first if first is not None else f"GET / HTTP/1.1\r\nHost: {name}\r\nConnection: close\r\n\r\n".encode())
            data = b""
            while b"WAY=" not in data or not data.endswith(b"\n"):
                part = sock.recv(4096)
                if not part:
                    break
                data += part
            one["ms"] = ms(start)
            one["way"] = way_of(data.decode("latin1"))
            one["said"] = data.decode("latin1").strip().splitlines()[-1][:90] if data else ""
            if not one["way"]:
                one["err"] = "CLOSED"
                continue
            return tries
        except OSError as ex:
            one["err"] = error_name(ex)
            one["ms"] = ms(start)
        finally:
            sock.close()
    return tries


def http(name, port=80, limit=6.0, family=0, first=None):
    start = time.monotonic()
    try:
        targets = find(name, port, socket.SOCK_STREAM)
    except OSError as ex:
        return {"way": "", "err": "NAME:" + error_name(ex), "ms": ms(start), "addrs": []}
    if family:
        targets = [t for t in targets if t[0] == family]
    found = ms(start)
    tries = connect(targets, port, name, limit, first)
    last = tries[-1] if tries else {"err": "NOADDR"}
    return {"way": last.get("way", ""), "err": last.get("err", ""), "ms": ms(start), "find_ms": found, "addrs": [t[1][0] for t in targets], "said": last.get("said", ""), "tries": tries}


def server_of_system():
    for line in open("/etc/resolv.conf"):
        parts = line.split()
        if len(parts) > 1 and parts[0] == "nameserver":
            return parts[1]
    return "127.0.0.1"


def dns(name, qtype, server="", how="udp", limit=6.0):
    server = server or server_of_system()
    start = time.monotonic()
    info = socket.getaddrinfo(server, 53, type=socket.SOCK_DGRAM if how == "udp" else socket.SOCK_STREAM, flags=socket.AI_NUMERICHOST)[0]
    sock = socket.socket(info[0], info[1])
    sock.settimeout(limit)
    try:
        sock.connect(info[4])
        raw = dnsmini.query(name, qtype, os.getpid() & 0xFFFF)
        if how == "udp":
            sock.send(raw)
            data = sock.recv(4096)
        else:
            sock.sendall(struct.pack("!H", len(raw)) + raw)
            head = sock.recv(2)
            data = sock.recv(struct.unpack("!H", head)[0]) if len(head) == 2 else b""
        rcode, found = dnsmini.answers(data)
        return {"rcode": rcode, "answers": [f"{k} {text}" for k, _, text in found], "ttl": min([t for _, t, _ in found], default=None), "ms": ms(start)}
    except (OSError, struct.error, IndexError) as ex:
        return {"rcode": "", "err": error_name(ex), "answers": [], "ttl": None, "ms": ms(start)}


def search(name, qtype):
    """Asks the way mail programs do: the C library appends the search domain of the network when the plain name gives nothing."""
    import ctypes
    call = None
    for library in ("libc.so.6", "libresolv.so.2"):
        for symbol in ("res_search", "__res_search"):
            call = call or getattr(ctypes.CDLL(library), symbol, None)
    start = time.monotonic()
    buffer = ctypes.create_string_buffer(4096)
    size = call(name.encode(), 1, dnsmini.TYPES[qtype], buffer, 4096)
    found = dnsmini.answers(buffer.raw[:size])[1] if size > 0 else []
    return {"rcode": "NOERROR" if size > 0 else "NONE", "answers": [f"{k} {text}" for k, _, text in found], "ttl": None, "ms": ms(start)}


def listen(port, seconds):
    """A program that others in the home network connect to."""
    server = socket.create_server(("0.0.0.0", port))
    server.settimeout(seconds)
    try:
        conn, _ = server.accept()
        conn.recv(1000)
        conn.sendall(b"WAY=inbound\n")
        conn.close()
        return {"way": "inbound"}
    except OSError as ex:
        return {"way": "", "err": error_name(ex)}


def fire(address, token, count=40):
    """One packet per socket, and the socket is closed at once. The tunnel program then finds no owner."""
    for number in range(count):
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sock.sendto(f"{token} packet {number}".encode(), (address, 9000))
        sock.close()
        time.sleep(0.02)
    return {"way": "", "err": "", "sent": count}


def trace():
    """Where the connection comes out, as Cloudflare sees it. T1 = Tor. Nothing else of the answer is kept."""
    import urllib.request
    start = time.monotonic()
    try:
        with urllib.request.urlopen(urllib.request.Request("https://www.cloudflare.com/cdn-cgi/trace", headers={"User-Agent": "curl/8"}), timeout=40) as page:
            found = re.search(r"^loc=(\w+)", page.read(5000).decode("latin1"), re.M)
            return {"loc": found.group(1) if found else "none", "ms": ms(start)}
    except Exception as ex:
        return {"loc": "", "err": type(getattr(ex, "reason", ex)).__name__, "ms": ms(start)}


def udp(name, token, connected=True, count=1, limit=3.0, family=0, port=9000):
    start = time.monotonic()
    try:
        targets = find(name, port, socket.SOCK_DGRAM)
    except OSError as ex:
        return {"way": "", "err": "NAME:" + error_name(ex), "ms": ms(start)}
    if family:
        targets = [t for t in targets if t[0] == family]
    if not targets:
        return {"way": "", "err": "NOADDR", "ms": ms(start)}
    results, times = [], []
    for number in range(count):
        kind, target = targets[0]
        begin = time.monotonic()
        sock = socket.socket(kind, socket.SOCK_DGRAM)
        sock.settimeout(limit)
        try:
            text = f"{token} packet {number}".encode()
            if connected:
                sock.connect(target)
                sock.send(text)
                data = sock.recv(2000)
            else:
                sock.sendto(text, target)
                data, peer = sock.recvfrom(2000)
                if peer[0] != target[0]:
                    data = b"WAY=wrongpeer"
            results.append(way_of(data.decode("latin1")))
        except OSError as ex:
            results.append(error_name(ex))
        finally:
            sock.close()
        times.append(ms(begin))
    summary = {r: results.count(r) for r in dict.fromkeys(results)}
    good = [r for r in results if r in ("direct", "tor", "home")]
    return {"way": good[0] if good else "", "err": "" if good else results[-1], "results": summary, "ms": times[-1], "slowest_ms": max(times), "addr": targets[0][1][0]}


def ping(address, limit=2.0):
    six = ":" in address
    start = time.monotonic()
    try:
        sock = socket.socket(socket.AF_INET6 if six else socket.AF_INET, socket.SOCK_DGRAM, 58 if six else 1)
        sock.settimeout(limit)
        sock.setsockopt(socket.IPPROTO_IPV6 if six else socket.IPPROTO_IP, 25 if six else 11, 1)  # RECVERR: refusals become errors
        sock.connect((address, 0))
        sock.send(struct.pack("!BBHHH", 128 if six else 8, 0, 0 if six else 0xF7FE, 0, 1))
        sock.recv(1000)
        return {"way": "reply", "err": "", "ms": ms(start)}
    except OSError as ex:
        return {"way": "", "err": error_name(ex), "ms": ms(start)}


def hello(name):
    """The first packet of an encrypted connection, with the name in it."""
    context = ssl.create_default_context()
    outgoing = ssl.MemoryBIO()
    tls = context.wrap_bio(ssl.MemoryBIO(), outgoing, server_hostname=name)
    try:
        tls.do_handshake()
    except ssl.SSLWantReadError:
        pass
    return outgoing.read()


def bound(name, server, interface):
    """A planted leak: a question that is tied to the real adapter."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.settimeout(2)
    try:
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, interface.encode() + b"\0")
        sock.sendto(dnsmini.query(name, "A"), (server, 53))
        return {"rcode": dnsmini.answers(sock.recv(2000))[0]}
    except OSError as ex:
        return {"rcode": "", "err": error_name(ex)}


def stream(prefix, suffix, seconds, pause):
    """Asks for a new name again and again and says which kind of address came at what time."""
    out, start, number = [], time.monotonic(), 0
    while time.monotonic() - start < seconds:
        name = f"{prefix}{number:04d}{suffix}"
        begin = time.time()
        got = resolve(name)
        out.append([round(begin, 3), name, (got["addrs"] or [got.get("err", "")])[0], got["ms"]])
        number += 1
        time.sleep(pause)
    return {"asked": out}


def until(prefix, suffix, want, seconds):
    """Opens a new site every half second until the answer has the wanted text. For 'how long does it take after a change'."""
    start, number, seen = time.monotonic(), 0, []
    while time.monotonic() - start < seconds:
        begin = time.monotonic()
        got = http(f"{prefix}{number:03d}{suffix}", limit=2.0)
        seen.append(got["said"] or got["err"])
        if want in got["said"]:
            return {"way": got["way"], "after_ms": ms(start), "tries": seen[:3] + seen[-1:], "addrs": got["addrs"]}
        number += 1
        time.sleep(max(0, 0.5 - (time.monotonic() - begin)))
    return {"way": "", "after_ms": None, "tries": seen[-6:]}


def web(url, limit=60):
    """A real page, for the run with the real Tor."""
    import urllib.request
    start = time.monotonic()
    try:
        with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "curl/8"}), timeout=limit) as page:
            body = page.read(200000).decode("utf-8", "replace")
            return {"status": page.status, "is_tor": '"IsTor":true' in body.replace(" ", ""), "size": len(body), "ms": ms(start)}
    except Exception as ex:
        reason = getattr(ex, "reason", ex)
        return {"status": 0, "err": error_name(reason) if isinstance(reason, OSError) else type(reason).__name__, "ms": ms(start)}


def webs(*urls):
    """Several real pages one after the other, with the time for the name on its own."""
    out = []
    for url in urls:
        host = url.split("/")[2]
        begin = time.time()
        name = resolve(host)
        page = web(url, 20)
        out.append({"at": round(begin, 2), "host": host, "name_ms": name["ms"], "name": name.get("err", "ok"), "status": page["status"], "err": page.get("err", ""), "ms": page["ms"]})
    return {"pages": out}


if __name__ == "__main__":
    call = json.loads(sys.argv[1])
    function = {"http": http, "resolve": resolve, "dns": dns, "udp": udp, "ping": ping, "bound": bound, "stream": stream, "until": until, "web": web, "search": search, "listen": listen, "webs": webs, "fire": fire, "trace": trace}.get(call["op"])
    if call["op"] == "literal":
        address, port, name = call["args"][:3]
        first = hello(name) if call.get("tls") else None
        family = socket.AF_INET6 if ":" in address else socket.AF_INET
        result = connect([(family, (address, port))], port, name, call.get("limit", 6.0), first)[-1]
        result.setdefault("way", "")
        result.setdefault("err", "")
    else:
        result = function(*call["args"], **call.get("more", {}))
    print(json.dumps(result))
