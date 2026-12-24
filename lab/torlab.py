"""Part B: an own way per program. One real Tor, many SOCKS logins at the same time, read through the control port.

Only counts, countries and shortened hashes are printed, never addresses of relays."""
import collections
import hashlib
import json
import os
import re
import socket
import ssl
import statistics
import struct
import subprocess
import sys
import threading
import time

CHECK_HOST, CHECK_PATH = "check.torproject.org", "/api/ip"
BIG_HOST, BIG_PATH = "dist.torproject.org", "/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz"
MAGIC = "<torS0X>0"          # the form Tor's specification asks new programs to use: token in the password


def short(text):
    return hashlib.sha256(text.encode()).hexdigest()[:8]


def fields(line):
    result = {}
    for key, value in re.findall(r'(\w+)=("(?:[^"\\]|\\.)*"|\S+)', line):
        result[key] = re.sub(r"\\(.)", r"\1", value[1:-1]) if value.startswith('"') else value
    return result


class Control:
    def __init__(self, port, cookie):
        self.sock = socket.create_connection(("127.0.0.1", port), 10)
        self.sock.settimeout(60)
        self.reader = self.sock.makefile("r", encoding="utf-8", errors="replace", newline="\r\n")
        with open(cookie, "rb") as file:
            self.ask("AUTHENTICATE " + file.read().hex())

    def ask(self, command):
        self.sock.sendall(command.encode() + b"\r\n")
        return self.answer()

    def answer(self):
        lines = []
        while True:
            line = self.reader.readline().rstrip("\r\n")
            if not line:
                raise ConnectionError("control port closed")
            if line[3] == "+":
                lines.append(line[4:])
                while (data := self.reader.readline().rstrip("\r\n")) != ".":
                    lines.append(data)
                continue
            lines.append(line[4:] if line[0] == "2" else line)
            if line[3] == " ":
                return lines

    def info(self, key):
        lines = self.ask("GETINFO " + key)
        if lines[0].startswith("5"):
            return []
        if lines[0] == key + "=":
            return lines[1:-1]
        return [lines[0].partition("=")[2]] if lines[0].partition("=")[2] else []


class Circuit:
    def __init__(self, line):
        words = line.split(" ")
        self.id, self.status = words[0], words[1]
        self.hops = [h.split("~")[0].split("=")[0].lstrip("$") for h in words[2].split(",")] if len(words) > 2 and words[2].startswith("$") else []
        data = fields(line)
        self.purpose = data.get("PURPOSE", "")
        self.set = data.get("CONFLUX_ID", "")
        self.user, self.password = data.get("SOCKS_USERNAME"), data.get("SOCKS_PASSWORD")
        self.login = None if self.user is None and self.password is None else (self.user or "", self.password or "")
        self.way = "set-" + self.set if self.set else "circ-" + self.id     # both legs of a Conflux pair are one way
        self.exit = self.hops[-1] if self.hops else None


class Lab:
    def __init__(self, control, cookie, socks_host, socks):
        self.ctl, self.host, self.port, self.lock = Control(control, cookie), socks_host, socks, threading.Lock()
        self.events, self.watch = [], Control(control, cookie)
        self.watch.ask("SETEVENTS CIRC STREAM CIRC_MINOR")
        self.watch.sock.settimeout(None)
        threading.Thread(target=self.follow, daemon=True).start()
        self.rows, self.numbers, self.exits = [], {}, {}

    def follow(self):
        try:
            while True:
                line = self.watch.reader.readline().rstrip("\r\n")
                if not line:
                    return
                self.events.append((time.time(), line[4:]))
        except (OSError, ValueError):
            pass

    def circuits(self):
        with self.lock:
            return [Circuit(line) for line in self.ctl.info("circuit-status") if line]

    def by_login(self, circuits=None):
        """login -> ways (a way is a circuit, or a linked pair of circuits)"""
        result = collections.defaultdict(set)
        for circuit in circuits or self.circuits():
            if circuit.login and circuit.status == "BUILT":
                result[circuit.login].add(circuit.way)
        return result

    def exit_of(self, fingerprint):
        if fingerprint not in self.exits:
            with self.lock:
                line = next((l for l in self.ctl.info("ns/id/" + fingerprint) if l.startswith("r ")), "")
                address = line.split(" ")[6] if line else ""
                country = (self.ctl.info("ip-to-country/" + address) or ["??"])[0] if address else "??"
            self.exits[fingerprint] = (address, country)
        return self.exits[fingerprint]

    def streams_of(self, since=0.0):
        """login -> circuits its streams were attached to, read from the events (also for streams that are gone)"""
        result = collections.defaultdict(list)
        for when, line in list(self.events):
            words = line.split(" ")
            if when >= since and words[0] == "STREAM" and words[2] in ("SUCCEEDED",) and words[3] != "0":
                data = fields(line)
                if "SOCKS_USERNAME" in data or "SOCKS_PASSWORD" in data:
                    result[(data.get("SOCKS_USERNAME", ""), data.get("SOCKS_PASSWORD", ""))].append(words[3])
        return result

    def row(self, case, expected, seen, ok):
        # ok None: nothing to pass or fail, written down for information only
        ok = None if ok is None else bool(ok)
        self.rows.append({"case": case, "expected": expected, "seen": seen, "ok": ok})
        print(f"[{'info' if ok is None else 'ok' if ok else 'NOT OK'}] {case}: {seen}", flush=True)


def socks(host, port, login, target, target_port, timeout=110, receive_buffer=None):
    conn = socket.socket()
    try:
        if receive_buffer:
            conn.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, receive_buffer)
        conn.settimeout(timeout)
        conn.connect((host, port))
        if login is None:
            conn.sendall(b"\x05\x01\x00")
            if conn.recv(2) != b"\x05\x00":
                raise ConnectionError("no login refused")
        else:
            user, password = login[0].encode(), login[1].encode()
            conn.sendall(b"\x05\x01\x02")
            if conn.recv(2) != b"\x05\x02":
                raise ConnectionError("login refused")
            conn.sendall(bytes([1, len(user)]) + user + bytes([len(password)]) + password)
            if (answer := conn.recv(2))[1:] != b"\x00":
                raise ConnectionError(f"login not accepted ({answer.hex()})")
        name = target.encode()
        conn.sendall(b"\x05\x01\x00\x03" + bytes([len(name)]) + name + struct.pack("!H", target_port))
        reply = b""
        while len(reply) < 10:
            part = conn.recv(10 - len(reply))
            if not part:
                raise ConnectionError("closed before an answer")
            reply += part
        if reply[1]:
            raise ConnectionError(f"SOCKS error {reply[1]}")
        return conn
    except BaseException:
        conn.close()
        raise


def ask(lab, login, page=True, port=None):
    """One request. Returns the time until the connection stood, and the address the site saw."""
    began, result = time.time(), {"login": login}
    try:
        with socks(lab.host, port or lab.port, login, CHECK_HOST, 443) as conn:
            result["connected"] = time.time() - began
            if page:
                with ssl.create_default_context().wrap_socket(conn, server_hostname=CHECK_HOST) as secure:
                    secure.sendall(f"GET {CHECK_PATH} HTTP/1.1\r\nHost: {CHECK_HOST}\r\nConnection: close\r\n\r\n".encode())
                    text = b""
                    while part := secure.recv(4096):
                        text += part
                if found := re.search(rb'"IP":\s*"([^"]+)"', text):
                    result["ip"], result["tor"] = found[1].decode(), b'"IsTor":true' in text.replace(b" ", b"")
                result["done"] = time.time() - began
            else:
                time.sleep(2)
    except (OSError, ConnectionError, IndexError) as error:
        result["error"] = f"{type(error).__name__} {error}"
        result["after"] = time.time() - began
    return result


def at_once(lab, logins, gap=0.0, **options):
    results = [None] * len(logins)

    def one(index):
        time.sleep(index * gap)
        results[index] = ask(lab, logins[index], **options)

    jobs = [threading.Thread(target=one, args=(i,)) for i in range(len(logins))]
    [job.start() for job in jobs]
    [job.join() for job in jobs]
    return results


def times(results, key="connected"):
    values = sorted(r[key] for r in results if key in r)
    if not values:
        return "no times"
    return (f"fastest {values[0]:.1f} s, middle {statistics.median(values):.1f} s, 9 of 10 within {values[int(len(values) * 0.9) - 1]:.1f} s, "
            f"slowest {values[-1]:.1f} s")


def problems(results):
    count = collections.Counter(re.sub(r"\d{3,}", "", r["error"]) for r in results if "error" in r)
    return ", ".join(f"{n} x {text}" for text, n in count.items()) or "none"


class Slow:
    """A download that is read slowly, so that it is still running when a circuit is closed."""

    def __init__(self, lab, login):
        self.bytes, self.error, self.broken_at, self.fast, self.stop, self.total, self.complete = 0, None, None, False, False, 0, False
        self.thread = threading.Thread(target=self.run, args=(lab, login), daemon=True)
        self.thread.start()

    def run(self, lab, login):
        try:
            with ssl.create_default_context().wrap_socket(
                    socks(lab.host, lab.port, login, BIG_HOST, 443, receive_buffer=16384), server_hostname=BIG_HOST) as conn:
                conn.settimeout(30)
                conn.sendall(f"GET {BIG_PATH} HTTP/1.1\r\nHost: {BIG_HOST}\r\nConnection: close\r\n\r\n".encode())
                while not self.stop:
                    part = conn.recv(65536 if self.fast else 2048)
                    if not self.total and (found := re.search(rb"Content-Length: (\d+)", part, re.I)):
                        self.total = int(found[1])
                    self.bytes += len(part)
                    if self.total and self.bytes >= self.total:
                        self.complete = True
                        return
                    if not part:
                        raise ConnectionError("closed")
                    if not self.fast:
                        time.sleep(0.2)
        except (OSError, ConnectionError) as error:
            self.error, self.broken_at = f"{type(error).__name__}: {error}", time.time()


def describe(lab, ways, circuits):
    """exits of the ways: different relays, different addresses, countries"""
    exits = {c.way: c.exit for c in circuits if c.way in ways and c.exit}
    relays = set(exits.values())
    addresses = {lab.exit_of(f)[0] for f in relays}
    countries = collections.Counter(lab.exit_of(f)[1] for f in exits.values())
    return exits, relays, addresses, countries


def moves(lab, logins, since):
    """Every change of a login from one way to another, with the reason Tor gave in its events, if there was one."""
    way, closed, detached, used = {}, {}, {}, collections.defaultdict(list)
    for when, line in list(lab.events):
        words, data = line.split(" "), fields(line)
        if words[0] == "CIRC":
            if data.get("CONFLUX_ID"):
                way[words[1]] = "set-" + data["CONFLUX_ID"]
            if words[2] in ("CLOSED", "FAILED"):
                closed[words[1]] = (when, data.get("REMOTE_REASON") or data.get("REASON", "closed"))
        elif words[0] == "STREAM":
            login = (data.get("SOCKS_USERNAME", ""), data.get("SOCKS_PASSWORD", ""))
            if words[2] in ("DETACHED", "FAILED"):
                detached.setdefault((login, words[3]), (when, data.get("REASON", "?")))
            elif words[2] == "SUCCEEDED" and words[3] != "0":
                used[login].append((when, words[3]))
    found = []
    for login in logins:
        steps = used.get(login, [])
        for (_, old), (when, new) in zip(steps, steps[1:]):
            if when < since or old == new or way.get(old, old) == way.get(new, new):
                continue
            if old in closed and closed[old][0] <= when:
                found.append(f"old circuit closed ({closed[old][1]})")
            elif (login, old) in detached and detached[login, old][0] <= when:
                found.append(f"request gave up on the old circuit ({detached[login, old][1]})")
            else:
                found.append("no reason, the old circuit was fine")
    return collections.Counter(found)


def settings_conflux(lab):
    return lab.numbers.get("Conflux") == "on"


def own_ways(lab, title, logins, results, began, one_exit=False, limit=False):
    """The main question: does every login have a circuit that no other login has?"""
    circuits = lab.circuits()
    ways = {login: w for login, w in lab.by_login(circuits).items() if login in set(logins)}
    shared = collections.Counter(w for group in ways.values() for w in group)
    used = lab.streams_of(began)
    circuit_login = {c.id: c.login for c in circuits}
    wrong = sum(1 for login in logins for cid in used.get(login, []) if cid in circuit_login and circuit_login[cid] != login)
    good = [r for r in results if "connected" in r]
    double = [w for w, n in shared.items() if n > 1]
    pairs = sum(1 for w in shared if w.startswith("set-"))
    exits, relays, addresses, countries = describe(lab, set(shared), circuits)
    # The list only has circuits that still live; which circuit a request took is also known from the events.
    by_circuit = collections.defaultdict(set)
    for login in logins:
        for cid in used.get(login, []):
            by_circuit[cid].add(login)
    double += [cid for cid, group in by_circuit.items() if len(group) > 1]
    ok = len(good) == len(set(logins)) == sum(bool(used.get(login)) for login in logins) and not double and not wrong
    limit = limit or settings_conflux(lab)      # there it is only the counter test
    if limit:       # too many at once: that some do not get through is known, that nobody shares a way must hold
        ok = not double and not wrong
    lab.row(f"{title}: own circuit for each login", f"{len(set(logins))} logins, {len(set(logins))} own ways, none shared",
            f"{len(good)} of {len(logins)} connected; {len(ways)} logins in the circuit list with {len(shared)} ways "
            f"({pairs} of them Conflux pairs), {len(double)} shared, {wrong} streams on a foreign circuit", ok)
    lab.row(f"{title}: exits", "all the same" if one_exit else "mostly different", f"{len(relays)} different exit relays, {len(addresses)} different addresses, "
            f"countries {dict(countries.most_common(8))}", (None if settings_conflux(lab) else len(relays) == 1) if one_exit else len(relays) > 1)
    lab.row(f"{title}: time until connected", "seconds, no failure", f"{times(results)}; failures: {problems(results)}", None if limit else len(good) == len(logins))
    lab.numbers[f"{title}: circuits in Tor"] = launches(lab, began)
    return ways


def launches(lab, began):
    """What Tor did in this phase: circuits started, built, given up, and how long building took."""
    start, build, count, reasons = {}, [], collections.Counter(), collections.Counter()
    for when, line in list(lab.events):
        words = line.split(" ")
        if when < began or words[0] != "CIRC":
            continue
        cid, status = words[1], words[2]
        if status == "LAUNCHED":
            start[cid] = when
            count["started"] += 1
        elif status == "BUILT" and cid in start:
            build.append(when - start[cid])
            count["built"] += 1
        elif status in ("FAILED", "CLOSED"):
            data = fields(line)
            count[status.lower()] += 1
            reasons[data.get("REASON", "?") + ("/" + data["REMOTE_REASON"] if "REMOTE_REASON" in data else "")] += 1
    seconds = sorted(when - began for when in start.values())
    middle = f"{statistics.median(build):.1f} s" if build else "none"
    return (f"{dict(count)}, building took {middle} in the middle, last one started after {seconds[-1] if seconds else 0:.0f} s, "
            f"given up because {dict(reasons.most_common(5))}")


def close_login(lab, login):
    ids = [c.id for c in lab.circuits() if c.login == login]
    with lab.lock:
        answers = [lab.ctl.ask("CLOSECIRCUIT " + cid)[0] for cid in ids]
    return ids, answers


def setconf(lab, text):
    with lab.lock:
        answer = lab.ctl.ask(text)
    print(re.sub(r"\$\w+", "(relay)", text), "->", answer, flush=True)
    return answer[0].startswith("OK")


def stay(lab, token, title):
    """Does a login stay on one way while a program goes on working? 12 logins, one request every 5 seconds."""
    steady_ones = [token("stable" + title[:4].strip(), i) for i in range(1, 13)]
    began = time.time()
    rounds = 0
    while time.time() - began < 90:
        at_once(lab, steady_ones, page=False)
        rounds += 1
        time.sleep(3)
    listed, used = {c.id: c for c in lab.circuits()}, lab.streams_of(began)
    ways = [len({listed[c].way if c in listed else c for c in used.get(login, [])}) for login in steady_ones]
    exits = [len({listed[c].exit for c in used.get(login, []) if c in listed}) for login in steady_ones]
    why = moves(lab, steady_ones, began)
    jumped = sum(n for text, n in why.items() if text.startswith("no reason"))
    lab.row(f"{title}12 logins, {rounds} requests each within 90 s", "for information" if title else "counter test: some logins jump to another way without a reason" if settings_conflux(lab) else "each login stays on one way, or Tor gave a reason", f"{sum(w == 1 for w in ways)} of 12 stayed; ways per login {sorted(ways)}, "
            f"different exits per login {sorted(exits)}; changes: {dict(why) or 'none'}", None if title else jumped if settings_conflux(lab) else not jumped)


def run_main(lab, plain_port, keep_port, steps, settings):
    token = lambda group, i: (MAGIC, f"{group}-{i:02d}-{os.urandom(8).hex()}")
    with lab.lock:
        lab.numbers["tor"] = (lab.ctl.info("version") or [""])[0]
    lab.numbers["Conflux"] = settings.get("conflux", "off")

    if "crowd" in steps:        # nothing else on this Tor: many logins at once as the first thing it has to do
        time.sleep(settings.get("wait", 0))
        many = [token("crowd", i) for i in range(1, settings["crowd"] + 1)]
        began = time.time()
        results = at_once(lab, many, page=False, gap=settings.get("gap", 0))
        own_ways(lab, settings["title"], many, results, began)
        if "burst" in steps:    # the same Tor again, now with many circuits it already has to keep
            for count in (60, 100):
                many = [token(f"burst{count}", i) for i in range(1, count + 1)]
                began = time.time()
                results = at_once(lab, many, page=False)
                own_ways(lab, f"straight after that {count} more at once" + (" (LIMIT)" if count > 60 else ""), many, results, began, limit=count > 60)
        if "live" in steps:     # the same Tor before and after ConfluxEnabled is switched off while it runs
            stay(lab, token, "Conflux on: ")
            setconf(lab, "SETCONF ConfluxEnabled=0")
            time.sleep(5)
            pairs = sum(1 for c in lab.circuits() if c.set)
            stay(lab, token, "ConfluxEnabled switched to 0 while running: ")
            lab.numbers["legs of Conflux pairs 5 s after the switch"] = pairs
        return

    # 1. thirty logins at the same time
    logins = [token("app", i) for i in range(1, 31)]
    began = time.time()
    first = at_once(lab, logins)
    own_ways(lab, "30 at once", logins, first, began)
    seen = [r["ip"] for r in first if "ip" in r]
    for index, result in enumerate(first):
        if "connected" in result and "ip" not in result:    # the connection stood, but the site gave no page: one more try on the same login
            again = ask(lab, logins[index])
            lab.numbers["connection stood but no page came, second try"] = lab.numbers.get("connection stood but no page came, second try", []) + [again.get("error", "page came")]
            first[index] = again
    seen = [r["ip"] for r in first if "ip" in r]
    lab.row("30 at once: address the site saw", "30 answers through Tor", f"{len(seen)} answers, {sum(r.get('tor', False) for r in first)} known as Tor, "
            f"{len(set(seen))} different addresses, {times(first, 'done')}", len(seen) == 30 and all(r.get("tor") for r in first))
    raw = [c for c in lab.circuits() if c.login == logins[0]]
    lab.numbers["fields of a circuit"] = {"legs of login 1": len(raw), "SOCKS_USERNAME": raw[0].user if raw else None,
                                          "password in the list is the token": bool(raw) and raw[0].password == logins[0][1],
                                          "purposes": sorted({c.purpose for c in raw})}

    # 2. the same logins again: same circuit (counter test: the check can see "the same", too)
    if "again" in steps:
        before = lab.by_login()
        began = time.time()
        second = at_once(lab, logins, page=False)
        used, circuits = lab.streams_of(began), {c.id: c.way for c in lab.circuits()}
        same = sum(1 for login in logins if used.get(login) and all(circuits.get(cid) in before[login] for cid in used[login]))
        moved = [circuits.get(cid, "gone") for login in logins for cid in used.get(login, []) if circuits.get(cid) not in before[login]]
        why = moves(lab, logins, began)
        lab.row("The same 30 logins a second time", "each on the circuit it already has, or Tor gave a reason", f"{same} of 30 on their old circuit, the others on: "
                f"{dict(collections.Counter('a prebuilt Conflux pair' if way.startswith('set-') else 'another single circuit' for way in moved))}; changes: {dict(why) or 'none'}; {times(second)}",
                same + sum(why.values()) == 30 and not any(text.startswith("no reason") for text in why))

    # 3. counter test: isolation by login switched off on another port of the same Tor
    if "plain" in steps:
        began = time.time()
        plain = [token("plain", i) for i in range(1, 31)]
        results = at_once(lab, plain, page=False, port=plain_port)
        used = {circuits_way(lab, cid) for group in lab.streams_of(began).values() for cid in group}
        lab.row("Counter test: port with NoIsolateSOCKSAuth", "the 30 logins share circuits", f"{sum('connected' in r for r in results)} of 30 connected over {len(used)} ways",
                0 < len(used) < 15)

    # 4. close the circuits of one login while downloads of others are running
    if "close" in steps:
        victim, others = logins[6], logins[:5]
        loads = {login: Slow(lab, login) for login in [*others, victim]}
        time.sleep(8)
        before = lab.by_login()
        running = sum(load.error is None and load.bytes > 0 for load in loads.values())
        at_close = loads[victim].bytes
        closed_at = time.time()
        ids, answers = close_login(lab, victim)
        loads[victim].fast = True       # what Tor had already received still comes; after that the connection is gone
        time.sleep(3)
        after = lab.by_login()
        dead = loads[victim]
        untouched = sum(1 for login in logins if login != victim and before[login] <= after.get(login, set()) and before[login])
        new = ask(lab, victim)
        now = lab.by_login()
        counts = {login: load.bytes for login, load in loads.items()}
        for login in others:
            loads[login].fast = True
        time.sleep(10)
        # A broken one ends with an error as soon as the rest is read, see the victim. So: no error, and still growing long after that.
        later = {login: load.bytes for login, load in loads.items()}
        time.sleep(5)
        alive = [login for login in others if loads[login].complete or loads[login].error is None and loads[login].bytes > later[login]]
        for load in loads.values():
            load.stop = True
        lab.row("Close one login: its circuits", "closed, its download breaks",
                f"{len(ids)} circuits closed with {dict(collections.Counter(answers))}, {running} of 6 downloads were running; its download ended "
                + (f"{dead.broken_at - closed_at:.1f} s later with {(dead.bytes - at_close) / 1000:.0f} kB that were still on the way, {dead.bytes / 1e6:.1f} of {dead.total / 1e6:.1f} MB ({dead.error[:60]})"
                   if dead.broken_at else "NOT"),
                ids and all(a.startswith(("OK", "552")) for a in answers) and dead.broken_at and not dead.complete)
        lab.row("Close one login: the others", "29 keep their circuits, 5 downloads go on", f"{untouched} of 29 have the same circuits, {len(alive)} of 5 downloads went on "
                f"({', '.join(str(round((loads[l].bytes - counts[l]) / 1e6, 1)) for l in others)} MB more, {sum(loads[l].complete for l in others)} complete)", untouched == 29 and len(alive) == 5)
        fresh = now.get(victim, set())
        lab.row("Close one login: its next request", "a new circuit", f"{'error ' + new['error'] if 'error' in new else 'connected after %.1f s' % new['connected']}, "
                f"{len(fresh)} way(s), {len(fresh & before[victim])} of them old", "connected" in new and fresh and not fresh & before[victim])

    # 5. how often does a new circuit also have a new exit? And one leg of a Conflux pair only.
    if "renew" in steps:
        old_exit = {c.login: c.exit for c in lab.circuits() if c.login}
        group = logins[10:25]
        for login in group:
            close_login(lab, login)
        renewed = at_once(lab, group, page=False)
        new_exit = {c.login: c.exit for c in lab.circuits() if c.login and c.status == "BUILT"}
        pairs = [(old_exit.get(l), new_exit.get(l)) for l in group if old_exit.get(l) and new_exit.get(l)]
        changed = sum(a != b for a, b in pairs)
        lab.row("New route for 15 logins: is the exit another one?", "mostly", f"{changed} of {len(pairs)} have another exit relay; {times(renewed)}", pairs and changed >= len(pairs) * 0.7)
        linked = collections.defaultdict(list)
        for circuit in lab.circuits():
            if circuit.set and circuit.login in logins:
                linked[circuit.login].append(circuit)
        double = next(((login, legs) for login, legs in linked.items() if len(legs) == 2 and legs[0].set == legs[1].set), None)
        if double:
            login, legs = double
            load = Slow(lab, login)
            time.sleep(5)
            with lab.lock:
                lab.ctl.ask("CLOSECIRCUIT " + legs[0].id)
            time.sleep(2)
            again = ask(lab, login, page=False)
            way = lab.by_login().get(login, set())
            load.fast = True
            time.sleep(12)
            load.stop = True
            lab.row("Close only one of the two legs of a Conflux pair", "not enough for a new route",
                    f"next request {'connected' if 'connected' in again else again.get('error')}, the old pair is {'still there' if legs[0].way in way else 'gone'}; "
                    f"a running download {'broke' if load.error else 'went on'}", True)
        else:
            lab.row("Close only one of the two legs of a Conflux pair", "only if there are pairs", "no login has a pair, nothing to try", True)

    # 6. other forms of the login
    if "forms" in steps:
        forms = {"name and password, old form": ("app-name", "secret"), "name and empty password": ("app-name-only", ""), "marker of the new form, unknown type": ("<torS0X>9", "x"),
                 "no login": None}
        for name, login in forms.items():
            answer = ask(lab, login, page=False)
            listed = login is not None and login in lab.by_login()
            refuse = name.startswith("marker")
            lab.row(f"Form of the login: {name}", "refused" if refuse else "works", f"{'connected' if 'connected' in answer else 'refused: ' + answer['error']}, "
                    f"{'in' if listed else 'not in'} the circuit list under its name", ("error" in answer) == refuse)

    # 8. a pinned exit country
    if "pinned" in steps:
        with lab.lock:
            listing = lab.ctl.info("ns/all")
        exits, address = collections.defaultdict(list), None
        for line in listing:
            if line.startswith("r "):
                address = line.split(" ")[6]
            elif line.startswith("s ") and {"Exit", "Running", "Valid", "Fast"} <= set(line.split()) and "BadExit" not in line:
                exits[address].append(1)
        with lab.lock:
            countries = collections.Counter({})
            for address, relays in exits.items():
                countries[(lab.ctl.info("ip-to-country/" + address) or ["??"])[0]] += len(relays)
        lab.numbers["exit relays per country"] = dict(countries.most_common(12))
        small = next((c for c, n in sorted(countries.items(), key=lambda item: item[1]) if n >= 3 and c != "??"), None)
        big = next((c for c, _ in countries.most_common(2) if c == "de"), countries.most_common(1)[0][0])
        old = lab.by_login()
        for country in filter(None, (big, small)):
            load = Slow(lab, logins[2])
            time.sleep(5)
            setconf(lab, f"SETCONF ExitNodes={{{country}}}")
            time.sleep(2)
            load.fast = True
            time.sleep(12)
            load.stop = True
            lab.row(f"Exit pinned to {country} while connected: a running download", "goes on over the old exit", f"{'complete' if load.complete else load.error or 'still running'}, {load.bytes / 1e6:.1f} MB",
                    load.complete or not load.error and load.bytes > 1_000_000)
            keep = lab.by_login()
            kept = sum(1 for login in logins if old.get(login) and old[login] & keep.get(login, set()))
            began = time.time()
            again = at_once(lab, logins[:10], page=False)
            listed, used = {c.id: c for c in lab.circuits()}, lab.streams_of(began)
            there = sum(1 for login in logins[:10] if used.get(login) and all(cid in listed and lab.exit_of(listed[cid].exit)[1] == country for cid in used[login]))
            lab.row(f"Exit pinned to {country} ({countries[country]} exit relays) while connected: logins that were already there", "their next request leaves in the country",
                    f"right after the change {kept} of {len(logins)} still have an old circuit; the next requests of 10 of them: {there} leave in the country, "
                    f"{sum('connected' in r for r in again)} connected", there == 10)
            pinned = [token("pin" + country, i) for i in range(1, 31)]
            began = time.time()
            results = at_once(lab, pinned, page=False)
            ways = own_ways(lab, f"30 at once, exit pinned to {country}", pinned, results, began)
            listed = lab.circuits()
            mine = {w for group in ways.values() for w in group}
            outside = sum(1 for c in listed if c.way in mine and lab.exit_of(c.exit)[1] != country)
            lab.row(f"30 at once, exit pinned to {country}: country of the exits", "all in the country", f"{outside} circuits end elsewhere", outside == 0 and mine)
        relay = next((c.exit for c in lab.circuits() if c.exit and c.login in logins and lab.exit_of(c.exit)[0] in exits), None)
        if relay:
            setconf(lab, f"SETCONF ExitNodes=${relay}")
            time.sleep(2)
            single = [token("relay", i) for i in range(1, 31)]
            began = time.time()
            own_ways(lab, "30 at once, exit pinned to one relay", single, at_once(lab, single, page=False), began, one_exit=True)
        setconf(lab, "RESETCONF ExitNodes")

    if "stable" in steps:
        stay(lab, token, "")

    # 9. how long does a login keep its circuit? Ten minutes by default; here 20 seconds to see it.
    if "age" in steps:
        setconf(lab, "SETCONF MaxCircuitDirtiness=20")
        steady = {"normal port": (token("steady", 1), lab.port), "port with KeepAliveIsolateSOCKSAuth": (token("steady", 2), keep_port)}
        began = time.time()
        while time.time() - began < 56:
            for login, port in steady.values():
                ask(lab, login, page=False, port=port)
            time.sleep(1)
        used = lab.streams_of(began)
        ids = {name: list(dict.fromkeys(used.get(login, []))) for name, (login, _) in steady.items()}
        lab.row("A login in constant use for a minute, circuits age after 20 s", "normal port: new circuit again and again; KeepAlive port: stays",
                "; ".join(f"{name}: {len(group)} circuits for {len(used.get(steady[name][0], []))} requests" for name, group in ids.items()),
                len(ids["normal port"]) > 1 and len(ids["port with KeepAliveIsolateSOCKSAuth"]) == 1)
        setconf(lab, "RESETCONF MaxCircuitDirtiness")


def circuits_way(lab, cid):
    return next((c.way for c in lab.circuits() if c.id == cid), "circ-" + cid)


def run_apps(lab, plan):
    """End to end: programs without any proxy setting, through the tunnel, each with the login of its own outbound."""
    apps = plan["apps"]
    began = time.time()

    def start(app, *extra):
        return subprocess.Popen(plan["prefix"] + [app["path"], *(extra or app["args"])], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

    def finish(jobs, limit):
        texts, end = {}, time.time() + limit
        for name, job in jobs.items():
            try:
                texts[name] = job.communicate(timeout=max(1, end - time.time()))[0].decode(errors="replace")
            except subprocess.TimeoutExpired:
                subprocess.run([*plan["kill"], str(job.pid)], capture_output=True, check=False)
                texts[name] = "timeout"
        return texts

    texts = finish({app["id"]: start(app) for app in apps}, plan.get("limit", 110))
    circuits, used = lab.circuits(), lab.streams_of(began)
    way_of = {c.id: c.way for c in circuits}
    ways = {app["id"]: {way_of.get(cid, "circ-" + cid) for cid in used.get((MAGIC, app["token"]), [])} for app in apps if app.get("token")}
    got = sum('"IsTor":true' in text.replace(" ", "") for text in texts.values())
    shared = [w for w, n in collections.Counter(w for group in ways.values() for w in group).items() if n > 1]
    addresses = {found[1] for text in texts.values() if (found := re.search(r'"IP":\s*"([^"]+)"', text))}
    alone = sum(bool(group) for group in ways.values())
    seconds = sorted(float(found[1]) for text in texts.values() if (found := re.search(r"after ([\d.]+) s", text)))
    lab.row(f"{len(ways)} programs through the tunnel, one sing-box outbound with an own login each", "every program has its own circuit",
            f"{got} of {len(apps)} got a page through Tor, {alone} of {len(ways)} logins were seen by Tor, {len({w for g in ways.values() for w in g})} different ways, "
            f"{len(shared)} shared, {len(addresses)} different exit addresses" + (f", middle {statistics.median(seconds):.1f} s, slowest {seconds[-1]:.1f} s" if seconds else ""),
            alone == len(ways) and not shared and (got == len(apps) or not plan.get("pages", True)))
    if not all('"IsTor":true' in t.replace(" ", "") for t in texts.values()):
        print("answers that were no page:", collections.Counter(t.strip()[-160:] for t in texts.values() if '"IsTor"' not in t).most_common(5))
    if "slow" not in plan:
        return
    one, two = apps[2], apps[3]
    before = lab.by_login()
    # Both read slowly for 12 seconds and then as fast as they can: what is still on the way must not hide the break.
    jobs = {app["id"]: start(app, "-slow", f"https://{BIG_HOST}{BIG_PATH}", "12", "45") for app in (one, two)}
    time.sleep(9)
    ids, _ = close_login(lab, (MAGIC, one["token"]))
    texts = finish(jobs, 80)
    kept = lab.by_login().get((MAGIC, two["token"]), set()) >= before.get((MAGIC, two["token"]), {"nothing"})
    lab.row("New route for one of the programs in the tunnel", "its download breaks, the download of the other goes on to its end",
            f"{len(ids)} circuits closed; program 3: {texts[one['id']].strip().splitlines()[-1][:120]}; program 4: {texts[two['id']].strip().splitlines()[-1][:120]}, "
            f"its circuit {'is the same' if kept else 'changed'}",
            "broken" in texts[one["id"]] and ("complete" in texts[two["id"]] or "alive" in texts[two["id"]]) and kept)
    began = time.time()
    finish({app["id"]: start(app) for app in (one, two)}, 100)
    used = lab.streams_of(began)
    way_of = {c.id: c.way for c in lab.circuits()}
    now = {app["id"]: {way_of.get(cid) for cid in used.get((MAGIC, app["token"]), [])} for app in (one, two)}
    lab.row("Their next requests", "program 3 on a new circuit, program 4 on its old one",
            f"program 3: {'new' if now[one['id']] and not now[one['id']] & before[(MAGIC, one['token'])] else 'old or none'}, "
            f"program 4: {'old' if now[two['id']] and now[two['id']] <= before[(MAGIC, two['token'])] else 'new or none'}",
            now[one["id"]] and not now[one["id"]] & before[(MAGIC, one["token"])] and now[two["id"]] and now[two["id"]] <= before[(MAGIC, two["token"])])


def wait_ready(control, cookie, limit):
    began = time.time()
    while time.time() - began < limit:
        try:
            text = " ".join(Control(control, cookie).info("status/bootstrap-phase"))
            if "PROGRESS=100" in text:
                return time.time() - began
        except (OSError, ConnectionError):
            pass
        time.sleep(0.5)
    return None


def report(lab, heading, out):
    lines = [f"### {heading}", "", "| Case | Expected | Seen | Passed |", "|---|---|---|---|"]
    lines += [f"| {r['case']} | {r['expected']} | {r['seen']} | {'info' if r['ok'] is None else 'yes' if r['ok'] else 'NO'} |" for r in lab.rows]
    lines += [""] + [f"- {key}: {value}" for key, value in lab.numbers.items()] + [""]
    with open(out + ".md", "w", encoding="utf-8") as file:
        file.write("\n".join(lines))
    with open(out + ".json", "w", encoding="utf-8") as file:
        json.dump({"rows": lab.rows, "numbers": lab.numbers}, file, indent=1, default=str)


if __name__ == "__main__":
    options = json.loads(open(sys.argv[2], encoding="utf-8").read())
    ready = wait_ready(options["control"], options["cookie"], 150)
    if ready is None:
        with open(options["out"] + ".md", "w", encoding="utf-8") as file:
            file.write(f"### {options['heading']}\n\nTor did not reach 100 % within 150 seconds.\n")
        sys.exit(0)
    laboratory = Lab(options["control"], options["cookie"], options["host"], options["socks"])
    laboratory.numbers["Tor ready after waiting"] = f"{ready:.1f} s"
    try:
        if sys.argv[1] == "main":
            run_main(laboratory, options["plain"], options["keep"], options["steps"], options)
        else:
            run_apps(laboratory, options["plan"])
    except Exception as error:  # the table so far is worth more than a clean end
        import traceback
        traceback.print_exc()
        laboratory.row("The script itself", "runs to its end", f"{type(error).__name__}: {error}", False)
    report(laboratory, options["heading"], options["out"])
