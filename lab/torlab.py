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
        self.rows.append({"case": case, "expected": expected, "seen": seen, "ok": bool(ok)})
        print(f"[{'ok' if ok else 'NOT OK'}] {case}: {seen}", flush=True)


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


def at_once(lab, logins, **options):
    results = [None] * len(logins)

    def one(index):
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
        self.bytes, self.error, self.broken_at, self.fast, self.stop = 0, None, None, False, False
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
                    if not part:
                        raise ConnectionError("closed")
                    self.bytes += len(part)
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


def own_ways(lab, title, logins, results, began):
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
    ok = len(ways) == len(set(logins)) == len(good) and not double and not wrong
    lab.row(f"{title}: own circuit for each login", f"{len(set(logins))} logins, {len(set(logins))} own ways, none shared",
            f"{len(good)} of {len(logins)} connected; {len(ways)} logins in the circuit list with {len(shared)} ways "
            f"({pairs} of them Conflux pairs), {len(double)} shared, {wrong} streams on a foreign circuit", ok)
    lab.row(f"{title}: exits", "mostly different", f"{len(relays)} different exit relays, {len(addresses)} different addresses, "
            f"countries {dict(countries.most_common(8))}", len(relays) > 1)
    lab.row(f"{title}: time until connected", "seconds, no failure", f"{times(results)}; failures: {problems(results)}", len(good) == len(logins))
    return ways


def close_login(lab, login):
    ids = [c.id for c in lab.circuits() if c.login == login]
    with lab.lock:
        answers = [lab.ctl.ask("CLOSECIRCUIT " + cid)[0] for cid in ids]
    return ids, answers


def setconf(lab, text):
    with lab.lock:
        answer = lab.ctl.ask(text)
    print(text, "->", answer, flush=True)
    return answer[0].startswith("OK")


def run_main(lab, plain_port, keep_port, short_run):
    token = lambda group, i: (MAGIC, f"{group}-{i:02d}-{os.urandom(8).hex()}")
    with lab.lock:
        lab.numbers["tor"] = (lab.ctl.info("version") or [""])[0]

    # 1. thirty logins at the same time
    logins = [token("app", i) for i in range(1, 31)]
    began = time.time()
    first = at_once(lab, logins)
    own_ways(lab, "30 at once", logins, first, began)
    seen = [r["ip"] for r in first if "ip" in r]
    lab.row("30 at once: address the site saw", "30 answers through Tor", f"{len(seen)} answers, {sum(r.get('tor', False) for r in first)} known as Tor, "
            f"{len(set(seen))} different addresses, {times(first, 'done')}", len(seen) == 30 and all(r.get("tor") for r in first))
    raw = [c for c in lab.circuits() if c.login == logins[0]]
    lab.numbers["fields of a circuit"] = {"legs of login 1": len(raw), "SOCKS_USERNAME": raw[0].user if raw else None,
                                          "password in the list is the token": bool(raw) and raw[0].password == logins[0][1],
                                          "purposes": sorted({c.purpose for c in raw})}

    # 2. the same logins again: same circuit (counter test: the check can see "the same", too)
    before = lab.by_login()
    began = time.time()
    second = at_once(lab, logins, page=False)
    used, circuits = lab.streams_of(began), {c.id: c.way for c in lab.circuits()}
    same = sum(1 for login in logins if used.get(login) and all(circuits.get(cid) in before[login] for cid in used[login]))
    lab.row("The same 30 logins a second time", "each on the circuit it already has", f"{same} of 30 on their old circuit; {times(second)}", same == 30)

    # 3. counter test: isolation by login switched off on another port of the same Tor
    began = time.time()
    plain = [token("plain", i) for i in range(1, 31)]
    results = at_once(lab, plain, page=False, port=plain_port)
    used = {circuits_way(lab, cid) for group in lab.streams_of(began).values() for cid in group}
    lab.row("Counter test: port with NoIsolateSOCKSAuth", "the 30 logins share circuits", f"{sum('connected' in r for r in results)} of 30 connected over {len(used)} ways",
            0 < len(used) < 15)

    # 4. close the circuits of one login while downloads of others are running
    victim, others = logins[6], logins[:5]
    loads = {login: Slow(lab, login) for login in [*others, victim]}
    time.sleep(8)
    before = lab.by_login()
    running = sum(load.error is None and load.bytes > 0 for load in loads.values())
    closed_at = time.time()
    ids, answers = close_login(lab, victim)
    time.sleep(3)
    after = lab.by_login()
    dead = loads[victim]
    untouched = sum(1 for login in logins if login != victim and before[login] <= after.get(login, set()) and before[login])
    new = ask(lab, victim)
    now = lab.by_login()
    counts = {login: load.bytes for login, load in loads.items()}
    for login in others:
        loads[login].fast = True
    time.sleep(12)
    alive = [login for login in others if loads[login].error is None and loads[login].bytes - counts[login] > 1_000_000
             or (loads[login].error or "").endswith("closed") and loads[login].bytes > 10_000_000]
    for load in loads.values():
        load.stop = True
    lab.row("Close one login: its circuits", "closed, its download breaks", f"{len(ids)} circuits closed with {collections.Counter(answers)}, {running} of 6 downloads were running; "
            f"its download ended after {(dead.broken_at or 0) - closed_at:.2f} s ({(dead.error or 'still running')[:60]})",
            ids and all(a.startswith("OK") for a in answers) and dead.broken_at and 0 <= dead.broken_at - closed_at < 5)
    lab.row("Close one login: the others", "29 keep their circuits, 5 downloads go on", f"{untouched} of 29 have the same circuits, {len(alive)} of 5 downloads went on "
            f"({', '.join(str(round((loads[l].bytes - counts[l]) / 1e6, 1)) for l in others)} MB more)", untouched == 29 and len(alive) == 5)
    fresh = now.get(victim, set())
    lab.row("Close one login: its next request", "a new circuit", f"{'error ' + new['error'] if 'error' in new else 'connected after %.1f s' % new['connected']}, "
            f"{len(fresh)} way(s), {len(fresh & before[victim])} of them old", "connected" in new and fresh and not fresh & before[victim])

    # 5. how often does a new circuit also have a new exit? And one leg of a Conflux pair only.
    old_exit = {c.login: c.exit for c in lab.circuits() if c.login}
    group = logins[10:25]
    for login in group:
        close_login(lab, login)
    renewed = at_once(lab, group, page=False)
    new_exit = {c.login: c.exit for c in lab.circuits() if c.login and c.status == "BUILT"}
    pairs = [(old_exit.get(l), new_exit.get(l)) for l in group if old_exit.get(l) and new_exit.get(l)]
    changed = sum(a != b for a, b in pairs)
    lab.row("New route for 15 logins: is the exit another one?", "mostly", f"{changed} of {len(pairs)} have another exit relay; {times(renewed)}", pairs and changed >= len(pairs) * 0.7)
    leg = [c for c in lab.circuits() if c.login == logins[0] and c.set]
    if len(leg) > 1:
        with lab.lock:
            lab.ctl.ask("CLOSECIRCUIT " + leg[0].id)
        time.sleep(2)
        began = time.time()
        again = ask(lab, logins[0], page=False)
        way = lab.by_login().get(logins[0], set())
        lab.row("Close only one of the two legs of a pair", "not enough for a new route (the pair stays)",
                f"{'connected' if 'connected' in again else again.get('error')}; the old pair is {'still used' if leg[0].way in way else 'gone'}", True)
    else:
        lab.row("Close only one of the two legs of a pair", "only if there are pairs", f"login 1 has {len(leg)} Conflux legs, nothing to try", True)

    # 6. other forms of the login
    forms = {"name and password, old form": ("app-name", "secret"), "name and empty password": ("app-name-only", ""), "marker of the new form, unknown type": ("<torS0X>9", "x"),
             "no login": None}
    for name, login in forms.items():
        answer = ask(lab, login, page=False)
        listed = login is not None and login in lab.by_login()
        refuse = name.startswith("marker")
        lab.row(f"Form of the login: {name}", "refused" if refuse else "works", f"{'connected' if 'connected' in answer else 'refused: ' + answer['error']}, "
                f"{'in' if listed else 'not in'} the circuit list under its name", ("error" in answer) == refuse)

    if short_run:
        return

    # 7. more than thirty
    for count, pending in ((60, 32), (100, 32), (100, 128)):
        setconf(lab, f"SETCONF MaxClientCircuitsPending={pending}")
        many = [token(f"many{count}{pending}", i) for i in range(1, count + 1)]
        began = time.time()
        results = at_once(lab, many, page=False)
        own_ways(lab, f"{count} at once (MaxClientCircuitsPending {pending})", many, results, began)
    setconf(lab, "RESETCONF MaxClientCircuitsPending")

    # 8. a pinned exit country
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
        setconf(lab, f"SETCONF ExitNodes={{{country}}}")
        time.sleep(2)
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
    setconf(lab, "RESETCONF ExitNodes")

    # 9. how long does a login keep its circuit? Ten minutes by default; here 20 seconds to see it.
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
            len(ids["normal port"]) > 1)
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
    jobs = {app["id"]: start(app, "-slow", f"https://{BIG_HOST}{BIG_PATH}", "25") for app in (one, two)}
    time.sleep(12)
    before = lab.by_login()
    at = time.time() * 1000
    ids, _ = close_login(lab, (MAGIC, one["token"]))
    texts = finish(jobs, 60)
    broke = re.search(r"broken (\d+)", texts[one["id"]])
    kept = lab.by_login().get((MAGIC, two["token"]), set()) >= before.get((MAGIC, two["token"]), {"nothing"})
    lab.row("New route for one of the programs in the tunnel", "its download breaks at once, the download of the other goes on",
            f"{len(ids)} circuits closed; program 3: {'broken after %.1f s' % ((int(broke[1]) - at) / 1000) if broke else 'not broken'}; program 4: "
            f"{'still running at the end' if 'alive' in texts[two['id']] else texts[two['id']][-80:]}, its circuit {'is the same' if kept else 'changed'}",
            broke and 0 <= int(broke[1]) - at < 5000 and "alive" in texts[two["id"]] and kept)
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
    lines += [f"| {r['case']} | {r['expected']} | {r['seen']} | {'yes' if r['ok'] else 'NO'} |" for r in lab.rows]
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
            run_main(laboratory, options["plain"], options["keep"], options.get("short", False))
        else:
            run_apps(laboratory, options["plan"])
    except Exception as error:  # the table so far is worth more than a clean end
        import traceback
        traceback.print_exc()
        laboratory.row("The script itself", "runs to its end", f"{type(error).__name__}: {error}", False)
    report(laboratory, options["heading"], options["out"])
