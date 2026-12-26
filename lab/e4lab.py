"""Small helpers of experiment E4: start Tor with its configuration on standard input, talk to the control port,
make SOCKS requests, watch processes, and keep bridge data out of everything that is written down."""
import ctypes
import hashlib
import json
import os
import queue
import re
import socket
import ssl
import subprocess
import sys
import threading
import time

WIN = os.name == "nt"
EXE = ".exe" if WIN else ""


# ---------------------------------------------------------------- secrets: nothing of a bridge may be printed
class Secrets:
    def __init__(self):
        self.words = {}          # exact text -> replacement
        self.lock = threading.Lock()

    @staticmethod
    def tag(text):
        return hashlib.sha256(text.encode()).hexdigest()[:6]

    def add(self, text, kind):
        if text and len(text) >= 6:
            with self.lock:
                self.words[text] = f"<{kind}:{self.tag(text)}>"

    def add_bridge(self, line):
        for w in bridge_needles(line):
            self.add(w, "bridge")
        m = re.search(r"url=https?://([^/\s]+)", line)
        if m:
            self.add(m.group(1), "host")
        for k in ("fronts", "front"):
            m = re.search(rf"\b{k}=(\S+)", line)
            if m:
                for h in m.group(1).split(","):
                    self.add(h, "host")

    def scrub(self, text):
        with self.lock:
            words = sorted(self.words.items(), key=lambda kv: -len(kv[0]))
        for w, r in words:
            if w in text:
                text = text.replace(w, r)
        text = re.sub(r"\b[0-9A-Fa-f]{40}\b", lambda m: "<id:" + self.tag(m.group(0).upper()) + ">", text)
        text = re.sub(r"~[A-Za-z0-9]{1,19}\b", "~<nick>", text)
        text = re.sub(r"descriptor '[^']*'", "descriptor '<nick>'", text)
        text = re.sub(r"\[[A-Za-z0-9+/]{43}\]", "[<ed-id>]", text)

        def ip4(m):
            a = m.group(0)
            if a.startswith(("127.", "0.", "10.11.12.", "192.0.2.", "8.8.8.8")):
                return a
            return "<ip:" + self.tag(a) + ">"
        text = re.sub(r"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b", ip4, text)
        text = re.sub(r"\[?[0-9a-fA-F]{1,4}(?::[0-9a-fA-F]{0,4}){3,7}\]?", lambda m: m.group(0) if re.fullmatch(r"\d\d(:\d\d)+", m.group(0)) else "<ip6>", text)
        return text


def bridge_needles(line):
    """What of a bridge line must never be seen: address, fingerprint, cert, url."""
    parts = line.split()
    out = []
    if len(parts) > 1 and not parts[1].startswith(("192.0.2.", "[2001:db8")):
        out.append(parts[1])
        out.append(parts[1].rsplit(":", 1)[0].strip("[]"))
    for p in parts[2:]:
        if re.fullmatch(r"[0-9A-Fa-f]{40}", p):
            out.append(p)
        elif p.startswith(("cert=", "url=", "sqscreds=")):
            out.append(p.split("=", 1)[1])
    return [o for o in out if len(o) >= 7]


SECRETS = Secrets()
T0 = time.time()
_print_lock = threading.Lock()


def say(text):
    with _print_lock:
        print(f"[{time.time() - T0:6.1f}] {SECRETS.scrub(str(text))}", flush=True)


# ---------------------------------------------------------------- processes
if WIN:
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.OpenProcess.restype = ctypes.c_void_p
    k32.OpenProcess.argtypes = [ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32]
    k32.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    k32.CloseHandle.argtypes = [ctypes.c_void_p]
    k32.TerminateProcess.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
    k32.CreateToolhelp32Snapshot.restype = ctypes.c_void_p
    k32.CreateToolhelp32Snapshot.argtypes = [ctypes.c_uint32, ctypes.c_uint32]

    class PROCESSENTRY32W(ctypes.Structure):
        _fields_ = [("dwSize", ctypes.c_uint32), ("cntUsage", ctypes.c_uint32), ("th32ProcessID", ctypes.c_uint32),
                    ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", ctypes.c_uint32), ("cntThreads", ctypes.c_uint32),
                    ("th32ParentProcessID", ctypes.c_uint32), ("pcPriClassBase", ctypes.c_long), ("dwFlags", ctypes.c_uint32),
                    ("szExeFile", ctypes.c_wchar * 260)]
    k32.Process32FirstW.argtypes = [ctypes.c_void_p, ctypes.POINTER(PROCESSENTRY32W)]
    k32.Process32NextW.argtypes = [ctypes.c_void_p, ctypes.POINTER(PROCESSENTRY32W)]


def processes():
    """[(pid, parent pid, program name)] of everything that runs."""
    out = []
    if WIN:
        snap = k32.CreateToolhelp32Snapshot(2, 0)
        e = PROCESSENTRY32W()
        e.dwSize = ctypes.sizeof(e)
        ok = k32.Process32FirstW(snap, ctypes.byref(e))
        while ok:
            out.append((e.th32ProcessID, e.th32ParentProcessID, e.szExeFile))
            ok = k32.Process32NextW(snap, ctypes.byref(e))
        k32.CloseHandle(snap)
        return out
    for d in os.listdir("/proc"):
        if d.isdigit():
            try:
                with open(f"/proc/{d}/stat", encoding="utf-8", errors="replace") as f:
                    s = f.read()
                name = s[s.index("(") + 1:s.rindex(")")]
                rest = s[s.rindex(")") + 2:].split()
                if rest[0] not in "ZX":
                    out.append((int(d), int(rest[1]), name))
            except (OSError, ValueError):
                pass
    return out


def children(pid):
    return [(p, n) for p, pp, n in processes() if pp == pid and "conhost" not in n.lower()]


class Watch:
    """Tells when a process is gone. Holds a handle on Windows, compares the start time on Linux."""

    def __init__(self, pid):
        self.pid = pid
        if WIN:
            self.h = k32.OpenProcess(0x00100000 | 0x0001, 0, pid)     # SYNCHRONIZE | TERMINATE
        else:
            self.start = self._start()

    def _start(self):
        try:
            with open(f"/proc/{self.pid}/stat", encoding="utf-8", errors="replace") as f:
                s = f.read()
            rest = s[s.rindex(")") + 2:].split()
            return None if rest[0] in "ZX" else rest[19]
        except OSError:
            return None

    def alive(self):
        if WIN:
            return bool(self.h) and k32.WaitForSingleObject(self.h, 0) == 258
        return self.start is not None and self._start() == self.start

    def wait_gone(self, limit):
        t = time.time()
        while time.time() - t < limit:
            if not self.alive():
                return time.time() - t
            time.sleep(0.05)
        return None

    def kill(self):
        if WIN:
            if self.h:
                k32.TerminateProcess(self.h, 9)
        else:
            try:
                os.kill(self.pid, 9)
            except OSError:
                pass


# ---------------------------------------------------------------- torrc
def quoted(path):
    return '"' + path.replace("\\", "\\\\").replace('"', '\\"') + '"'


def path_encoding():
    """Tor on Windows opens files with the old 8 bit functions, so its configuration has to be in that code page."""
    return "mbcs" if WIN else "utf-8"


def hash_password(password):
    """The format of 'tor --hash-password': salted and iterated SHA-1 (RFC 2440), count byte 0x60."""
    salt = os.urandom(8)
    count = (16 + (0x60 & 15)) << ((0x60 >> 4) + 6)
    data = salt + password.encode()
    h = hashlib.sha1((data * (count // len(data) + 1))[:count]).hexdigest().upper()
    return "16:" + salt.hex().upper() + "60" + h


# ---------------------------------------------------------------- control port
class ControlClosed(Exception):
    pass


class Control:
    def __init__(self, port):
        self.sock = socket.create_connection(("127.0.0.1", port), 10)
        self.sock.settimeout(None)
        self.file = self.sock.makefile("rb")
        self.replies = queue.Queue()
        self.events = []
        self.cv = threading.Condition()
        self.closed = False
        self.lock = threading.Lock()
        threading.Thread(target=self._read, daemon=True).start()

    def _read(self):
        buf = []
        try:
            while True:
                raw = self.file.readline()
                if not raw:
                    break
                line = raw.decode("utf-8", "replace").rstrip("\r\n")
                code, sep, rest = line[:3], line[3:4], line[4:]
                if sep == "+":
                    data = []
                    while True:
                        d = self.file.readline().decode("utf-8", "replace").rstrip("\r\n")
                        if d == ".":
                            break
                        data.append(d)
                    rest += "\n" + "\n".join(data)
                buf.append(rest)
                if sep == " ":
                    if code == "650":
                        with self.cv:
                            self.events.append((time.time(), "\n".join(buf)))
                            self.cv.notify_all()
                    else:
                        self.replies.put((code, buf))
                    buf = []
        except (OSError, ValueError):
            pass
        self.closed = True
        self.replies.put(("", ["closed"]))
        with self.cv:
            self.cv.notify_all()

    def cmd(self, text, timeout=15):
        with self.lock:
            try:
                self.sock.sendall(text.encode("utf-8") + b"\r\n")
                return self.replies.get(timeout=timeout)
            except (OSError, queue.Empty) as e:
                return "", [f"no answer ({type(e).__name__})"]

    def info(self, key):
        code, lines = self.cmd("GETINFO " + key)
        if code != "250":
            return None
        v = lines[0]
        return v.split("=", 1)[1].strip("\n") if "=" in v else None

    def conf(self, key):
        code, lines = self.cmd("GETCONF " + key)
        return [x.split("=", 1)[1] if "=" in x else "" for x in lines] if code == "250" else None

    def wait_event(self, test, timeout, start=0):
        """First event for which test(text) is true, from list index 'start' on: (time, text) or None."""
        end = time.time() + timeout
        i = start
        with self.cv:
            while True:
                while i < len(self.events):
                    if test(self.events[i][1]):
                        return self.events[i]
                    i += 1
                left = end - time.time()
                if left <= 0 or self.closed:
                    return None
                self.cv.wait(min(left, 1))

    def close(self):
        try:
            self.sock.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass
        self.sock.close()


# ---------------------------------------------------------------- Tor
ALL = []


class Tor:
    """One Tor. Its whole configuration goes through standard input. 'none' is a file that does not exist: without it Tor
    would also read the torrc-defaults of another Tor on the same computer."""

    def __init__(self, name, tor_dir, data_dir, lines, data_line=None, cwd=None, encoding=None, geoip=True,
                 network_later=True, start=True, data=None, exe=None):
        self.name, self.tor_dir, self.data_dir = name, tor_dir, data_dir
        self.password = "pw-" + os.urandom(12).hex()
        self.hash = hash_password(self.password)
        SECRETS.add(self.password, "password")
        SECRETS.add(self.hash, "hash")
        conf = []
        if network_later:
            conf.append("DisableNetwork 1")
        conf += ["SocksPort 127.0.0.1:auto", "ControlPort 127.0.0.1:auto", "HashedControlPassword " + self.hash,
                 "ClientOnly 1", "AvoidDiskWrites 1", "Log notice stdout", "__ReloadTorrcOnSIGHUP 0",
                 "DormantCanceledByStartup 1"]
        if geoip:
            conf += ["GeoIPFile geoip", "GeoIPv6File geoip6"]
        if data_dir or data_line:
            conf.append(data_line or "DataDirectory " + quoted(data_dir))
        conf += list(lines)
        self.config = data if data is not None else ("\n".join(conf) + "\n").encode(encoding or path_encoding(), "replace")
        self.args = [exe or os.path.join(tor_dir, "tor" + EXE), "-f", "-", "--defaults-torrc", "none"]
        self.cwd = cwd or tor_dir
        self.log = []
        self.ctl = None
        self.login_time = None
        self.t_start = self.t_done = None
        self.proc = None
        ALL.append(self)
        if start:
            self.start()

    def start(self, close_stdin=True):
        env = dict(os.environ)
        if not WIN:
            env["LD_LIBRARY_PATH"] = self.tor_dir
        self.t_start = time.time()
        self.proc = subprocess.Popen(self.args, cwd=self.cwd, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                     stderr=subprocess.STDOUT)
        self.watch = Watch(self.proc.pid)
        threading.Thread(target=self._drain, daemon=True).start()
        try:
            self.proc.stdin.write(self.config)
            self.proc.stdin.flush()
            if close_stdin:
                self.proc.stdin.close()
        except OSError:
            pass
        return self

    def _drain(self):
        for raw in self.proc.stdout:
            self.log.append((time.time() - self.t_start, raw.decode("utf-8", "replace").rstrip()))

    def find(self, pattern, timeout=0):
        end = time.time() + timeout
        while True:
            for _, l in list(self.log):
                m = re.search(pattern, l)
                if m:
                    return m
            if time.time() >= end or (self.proc.poll() is not None and time.time() > end - timeout + 1):
                return None
            time.sleep(0.05)

    def warnings(self, n=3):
        return [l for _, l in self.log if "[warn]" in l or "[err]" in l][:n]

    def control(self, timeout=15, auth=True):
        m = self.find(r"Opened Control listener connection \(ready\) on 127\.0\.0\.1:(\d+)", timeout)
        if not m:
            return None
        self.control_port = int(m.group(1))
        try:
            self.ctl = Control(self.control_port)
        except OSError:                      # Tor opened the port and then ended, for example over its DataDirectory
            return None
        if auth:
            t = time.time()                  # the port is open before Tor has read its GeoIP files, so this can take long
            code, lines = self.ctl.cmd(f'AUTHENTICATE "{self.password}"', 90)
            self.login_time = time.time() - t
            if code != "250":
                say(f"{self.name}: control login failed {code} {lines}")
                return None
            self.ctl.cmd("SETEVENTS STATUS_CLIENT TRANSPORT_LAUNCHED STREAM CIRC ORCONN")
        return self.ctl

    def network_on(self):
        self.t_net = time.time()
        return self.ctl.cmd("SETCONF DisableNetwork=0")

    def wait_done(self, timeout):
        """Seconds until 100 %, or None."""
        e = self.ctl.wait_event(lambda x: "BOOTSTRAP PROGRESS=100" in x, timeout) if self.ctl else None
        if e:
            self.t_done = e[0]
            return e[0] - self.t_net
        return None

    def progress(self):
        p = [int(m.group(1)) for _, x in (self.ctl.events if self.ctl else []) for m in [re.search(r"BOOTSTRAP PROGRESS=(\d+)", x)] if m]
        return max(p) if p else 0

    def socks_port(self):
        v = self.ctl.info("net/listeners/socks") or ""
        m = re.search(r":(\d+)", v)
        return int(m.group(1)) if m else None

    def stop(self, limit=20):
        """Polite stop; returns (seconds until tor is gone, seconds until its transport programs are gone)."""
        kids = [Watch(p) for p, _ in children(self.proc.pid)]
        t = time.time()
        if self.ctl and not self.ctl.closed:
            self.ctl.cmd("SIGNAL HALT", 3)
        elif self.proc.poll() is None:
            self.proc.kill()
        gone = self.watch.wait_gone(limit)
        if gone is None:
            self.watch.kill()
        kids_gone = [k.wait_gone(max(0.1, limit - (time.time() - t))) for k in kids]
        for k in kids:
            k.kill()
        return gone, (None if None in kids_gone else (time.time() - t if kids else 0.0))


# ---------------------------------------------------------------- requests through SOCKS
class SocksError(Exception):
    pass


def socks_open(port, host, dport, user=None, password=None, timeout=60, note=None):
    s = socket.create_connection(("127.0.0.1", port), 10)
    s.settimeout(timeout)
    if note is not None:
        note["local"] = s.getsockname()[1]
    if user is None:
        s.sendall(b"\x05\x01\x00")
        if s.recv(2) != b"\x05\x00":
            raise SocksError("method")
    else:
        s.sendall(b"\x05\x01\x02")
        if s.recv(2) != b"\x05\x02":
            raise SocksError("method")
        u, p = user.encode(), (password or "x").encode()
        s.sendall(b"\x01" + bytes([len(u)]) + u + bytes([len(p)]) + p)
        if s.recv(2)[1:] != b"\x00":
            raise SocksError("login")
    try:
        addr = b"\x01" + socket.inet_aton(host) if re.fullmatch(r"[\d.]+", host) else b"\x03" + bytes([len(host)]) + host.encode()
    except OSError:
        addr = b"\x03" + bytes([len(host)]) + host.encode()
    s.sendall(b"\x05\x01\x00" + addr + dport.to_bytes(2, "big"))
    r = s.recv(10)
    if len(r) < 2:
        s.close()
        raise SocksError("closed without an answer")
    if r[1] != 0:
        s.close()
        raise SocksError(f"SOCKS answer {r[1]}")
    return s


def https_get(host, path, port=None, user=None, password=None, timeout=60, note=None):
    s = socks_open(port, host, 443, user, password, timeout, note) if port else socket.create_connection((host, 443), timeout)
    with ssl.create_default_context().wrap_socket(s, server_hostname=host) as t:
        t.sendall(f"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: curl/8\r\nAccept: */*\r\nConnection: close\r\n\r\n".encode())
        data = b""
        while True:
            try:
                b = t.recv(65536)
            except (ssl.SSLError, TimeoutError):
                break
            if not b:
                break
            data += b
    head, _, body = data.partition(b"\r\n\r\n")
    return int(head.split()[1]), body.decode("utf-8", "replace")


def is_tor(port, tries=3, **kw):
    """Real data through Tor: (True/False, exit address) by the Tor Project's own check."""
    last = ""
    for _ in range(tries):
        try:
            code, body = https_get("check.torproject.org", "/api/ip", port, **kw)
            m = re.search(r'\{.*"IsTor".*\}', body)
            if code == 200 and m:
                d = json.loads(m.group(0))
                return bool(d["IsTor"]), d["IP"]
            last = f"HTTP {code}"
        except (OSError, SocksError, ValueError, IndexError) as e:
            last = f"{type(e).__name__}: {e}"
        time.sleep(1)
    return None, last


# ---------------------------------------------------------------- a valid .onion name that nobody runs
def new_onion_name():
    """Well-formed version 3 name of a key made this moment (the private part is thrown away)."""
    import base64
    q = 2 ** 255 - 19
    d = -121665 * pow(121666, q - 2, q) % q
    by = 4 * pow(5, q - 2, q) % q
    xx = (by * by - 1) * pow(d * by * by + 1, q - 2, q) % q
    bx = pow(xx, (q + 3) // 8, q)
    if (bx * bx - xx) % q:
        bx = bx * pow(2, (q - 1) // 4, q) % q
    if bx & 1:
        bx = q - bx

    def add(a, b):
        k = d * a[0] * b[0] * a[1] * b[1] % q
        return ((a[0] * b[1] + b[0] * a[1]) * pow(1 + k, q - 2, q) % q, (a[1] * b[1] + a[0] * b[0]) * pow(1 - k, q - 2, q) % q)
    n, point, base = int.from_bytes(os.urandom(31), "little") | 1, (0, 1), (bx, by)
    while n:
        if n & 1:
            point = add(point, base)
        base = add(base, base)
        n >>= 1
    pub = (point[1] | (point[0] & 1) << 255).to_bytes(32, "little")
    check = hashlib.sha3_256(b".onion checksum" + pub + b"\x03").digest()[:2]
    return base64.b32encode(pub + check + b"\x03").decode().lower() + ".onion"
