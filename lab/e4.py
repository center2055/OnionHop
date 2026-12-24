"""Experiment E4: starting Tor and the bridge programs. Same script for Linux and Windows.
Runs only on a disposable machine. Writes out/result.md, out/result.json and out/logs/."""
import ctypes
import hashlib
import json
import os
import random
import re
import shutil
import socket
import ssl
import subprocess
import sys
import tarfile
import threading
import time
import urllib.request

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit("Not a disposable machine.")

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from torlab import (ALL, EXE, SECRETS, WIN, Control, SocksError, Tor, Watch, bridge_needles, children, hash_password, new_onion_name,  # noqa: E402
                    https_get, is_tor, path_encoding, processes, quoted, say, socks_open)

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath("out")
LOGS = os.path.join(OUT, "logs")
WORK = r"C:\e4lab" if WIN else "/tmp/e4lab"
LIMIT = 1320                                     # the script ends itself after this many seconds
START = time.time()
BUNDLE = "16.0.4"
BUNDLE_FILE = f"tor-expert-bundle-{'windows' if WIN else 'linux'}-x86_64-{BUNDLE}.tar.gz"
BUNDLE_SHA = "a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9" if WIN else "a5ac5838df392c793e98170ff86b4de01d85e9ac11a6471e5c8b6b60c83fc6c7"
LISTS = "https://raw.githubusercontent.com/center2055/OnionHop/421dba37d4f5e2db551aba89f824e7296e25fb44/android/app/src/main/assets/bridges/"
OLD_LINES = "https://raw.githubusercontent.com/center2055/OnionHop/421dba37d4f5e2db551aba89f824e7296e25fb44/OnionHop/src/OnionHopV3.Core/Services/BridgeSourceService.cs"
CONJURE_TORRC = "https://gitlab.torproject.org/api/v4/projects/tpo%2Fanti-censorship%2Fpluggable-transports%2Fconjure/repository/files/client%2Ftorrc/raw?ref=main"
SEP = "\\" if WIN else "/"
PT = "pluggable_transports" + SEP
LYREBIRD = PT + "lyrebird" + EXE
KINDS = "obfs4,webtunnel,snowflake,meek_lite"
PLUGIN = f"ClientTransportPlugin {KINDS} exec {LYREBIRD}"

ROWS = []
FACTS = []
LOCK = threading.Lock()


def row(group, case, expected, seen, ok, counter=False):
    """ok: True, False or None (only information)."""
    with LOCK:
        ROWS.append({"group": group, "case": case, "expected": expected, "seen": SECRETS.scrub(str(seen)), "ok": ok, "counter": counter})
    say(f"{'ok  ' if ok else 'info' if ok is None else 'FAIL'} [{group}] {case}: {seen}")
    write_result()


def fact(text):
    with LOCK:
        FACTS.append(SECRETS.scrub(text))
    say("fact: " + text)


def write_result(final=False):
    with LOCK:
        rows, facts = list(ROWS), list(FACTS)
    order = []
    for r in rows:
        if r["group"] not in order:
            order.append(r["group"])
    md = [f"# E4 on {'Windows' if WIN else 'Linux'}", "", "" if final else "(not finished)", ""]
    good = sum(1 for r in rows if r["ok"] is True)
    bad = sum(1 for r in rows if r["ok"] is False)
    md += [f"{good} as expected, {bad} not as expected, {sum(1 for r in rows if r['ok'] is None)} for information. {time.time() - START:.0f} s.", ""]
    for g in sorted(order):
        md += [f"## {g}", "", "| Case | Expected | Seen | |", "|---|---|---|---|"]
        for r in sorted((r for r in rows if r["group"] == g), key=lambda r: r["case"]):
            cell = [str(r[k]).replace("|", "\\|").replace("\n", " ") for k in ("case", "expected", "seen")]
            mark = {True: "ok", False: "NOT", None: "info"}[r["ok"]] + (" (counter test)" if r["counter"] else "")
            md.append("| " + " | ".join(cell) + f" | {mark} |")
        md.append("")
    md += ["## Facts", ""] + [f"- {f}" for f in facts] + [""]
    text = SECRETS.scrub("\n".join(md))
    with LOCK:
        with open(os.path.join(OUT, "result.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        with open(os.path.join(OUT, "result.json"), "w", encoding="utf-8", newline="\n") as f:
            f.write(SECRETS.scrub(json.dumps({"rows": rows, "facts": facts}, indent=1, ensure_ascii=False)))


def save_log(name, lines):
    with open(os.path.join(LOGS, name + ".txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write(SECRETS.scrub("\n".join(lines)) + "\n")


def save_tor(t, name=None):
    lines = [f"{a:7.2f} {l}" for a, l in t.log]
    if t.ctl:
        lines += ["", "events:"] + [f"{a - t.t_start:7.2f} {e}" for a, e in t.ctl.events if e.startswith(("STATUS_CLIENT", "TRANSPORT_LAUNCHED"))][:80]
    save_log(name or t.name, lines)


# ---------------------------------------------------------------- set-up
def fetch(url, tries=4):
    for i in range(tries):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "curl/8"}), timeout=60) as r:
                return r.read()
        except OSError as e:
            say(f"download try {i + 1} failed: {type(e).__name__}")
            time.sleep(2 + 3 * i)
    raise RuntimeError("download failed")


def get_bundle():
    data = None
    for base in ("https://dist.torproject.org/torbrowser", "https://archive.torproject.org/tor-package-archive/torbrowser"):
        try:
            d = fetch(f"{base}/{BUNDLE}/{BUNDLE_FILE}", 2)
            if hashlib.sha256(d).hexdigest() == BUNDLE_SHA:
                data = d
                break
        except RuntimeError:
            pass
    if data is None:
        raise RuntimeError("no Tor bundle with the right SHA-256")
    os.makedirs(WORK, exist_ok=True)
    arc = os.path.join(WORK, "bundle.tar.gz")
    with open(arc, "wb") as f:
        f.write(data)
    raw = os.path.join(WORK, "bundle")
    with tarfile.open(arc) as t:
        t.extractall(raw, filter="data")
    return raw


def make_tor_dir(raw, root):
    """The layout of the product: tor, its libraries, geoip, and only lyrebird in pluggable_transports."""
    d = os.path.join(root, "tor")
    os.makedirs(os.path.join(d, "pluggable_transports"), exist_ok=True)
    for n in os.listdir(os.path.join(raw, "tor")):
        p = os.path.join(raw, "tor", n)
        if os.path.isfile(p) and "gencert" not in n:
            shutil.copy2(p, d)
    shutil.copy2(os.path.join(raw, "tor", "pluggable_transports", "lyrebird" + EXE), os.path.join(d, "pluggable_transports"))
    for n in ("geoip", "geoip6"):
        shutil.copy2(os.path.join(raw, "data", n), d)
    return d


def load_bridges():
    out = {k: [] for k in ("obfs4", "webtunnel", "snowflake", "meek_lite")}
    for name in ("builtin.txt", "obfs4.txt", "webtunnel.txt"):
        for line in fetch(LISTS + name).decode("utf-8-sig").splitlines():
            k = line.split(" ", 1)[0]
            if k in out:
                out[k].append(line.strip())
                SECRETS.add_bridge(line)
    return out


def pick(kind, n, seed=0):
    r = random.Random(f"{kind}{seed}{'w' if WIN else 'l'}{os.environ.get('GITHUB_RUN_ID', '')}")
    lines = list(BRIDGES[kind])
    r.shuffle(lines)
    return lines[:n]


def bridge_conf(lines):
    return ["UseBridges 1"] + ["Bridge " + b for b in lines]


SEED = {"dir": None}
SEED_READY = threading.Event()


def new_data_dir(parent, name, seeded=True):
    d = os.path.join(parent, name)
    os.makedirs(d, exist_ok=True)
    if not WIN:
        os.chmod(d, 0o700)
    if seeded:
        SEED_READY.wait(200)
        if SEED["dir"]:
            for n in os.listdir(SEED["dir"]):
                if n.startswith("cached-"):
                    shutil.copy2(os.path.join(SEED["dir"], n), d)
    return d


# ---------------------------------------------------------------- A: standard input, process list
class CommandLines(threading.Thread):
    """Collects the command line of every process of every user while everything else runs."""

    def __init__(self):
        super().__init__(daemon=True)
        self.seen = {}           # command line -> number of times
        self.rounds = 0
        self.stop_now = False
        self.error = None

    def run(self):
        if WIN:
            script = ("$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; while($true){ "
                      "Get-CimInstance Win32_Process | ForEach-Object { if($_.CommandLine){ $_.CommandLine.Replace(\"`n\",' ') } }; '--round--'; Start-Sleep -Milliseconds 700 }")
            p = subprocess.Popen(["powershell", "-NoProfile", "-Command", script], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
            for raw in p.stdout:
                l = raw.decode("utf-8", "replace").strip()
                if l == "--round--":
                    self.rounds += 1
                elif l:
                    self.seen[l] = self.seen.get(l, 0) + 1
                if self.stop_now:
                    break
            p.kill()
            return
        while not self.stop_now:                # as the user 'nobody', to be sure that it is what any other user can read
            try:
                r = subprocess.run(["sudo", "-n", "-u", "nobody", "ps", "-ewwo", "args"], capture_output=True, timeout=20)
                for l in r.stdout.decode("utf-8", "replace").splitlines()[1:]:
                    self.seen[l] = self.seen.get(l, 0) + 1
                self.rounds += 1
            except (OSError, subprocess.TimeoutExpired) as e:
                self.error = str(e)
            time.sleep(0.4)

    def hits(self, needles):
        return [l for l in list(self.seen) if any(n in l for n in needles)]


def case_process_list(found):
    """Counter test: the way of 3.13, everything as arguments. Run beside the others, looked at in the end."""
    planted = "obfs4 192.0.2.77:4433 " + "AB" * 20 + " cert=PlantedForTheCounterTest0123456789 iat-mode=0"
    d = new_data_dir(ROOTS["plain"], "data-args", False)
    t = Tor("old-way", TORDIRS["plain"], d, [], start=False, data=b"")
    t.args = [os.path.join(TORDIRS["plain"], "tor" + EXE), "-f", "-", "--DisableNetwork", "1", "--SocksPort", "0", "--ControlPort", "auto",
              "--DataDirectory", d, "--UseBridges", "1", "--ClientTransportPlugin", "obfs4 exec " + LYREBIRD, "--Bridge", planted]
    t.start()
    time.sleep(15)
    t.stop()
    found.append("PlantedForTheCounterTest0123456789")


def case_stdin():
    g = "A. Configuration through standard input"
    tor = TORDIRS["main"]
    # 1. closed or not closed
    d = new_data_dir(ROOTS["main"], "data-open", False)
    t = Tor("stdin-open", tor, d, [], start=False)
    t.start(close_stdin=False)
    early = t.find("Opened Control listener", 6)
    t.proc.stdin.close()
    late = t.find("Opened Control listener", 10)
    row(g, "Input written but not closed, then closed", "Tor waits for the end of the input, starts after it is closed",
        f"control port before closing: {'yes' if early else 'no'}, after: {'yes' if late else 'no'}", not early and bool(late))
    t.control()
    t.stop()
    # 2. byte order mark, line ends, comments
    exe = os.path.join(tor, "tor" + EXE)
    env = dict(os.environ) if WIN else dict(os.environ, LD_LIBRARY_PATH=tor)

    def verify(data, *extra):
        r = subprocess.run([exe, "--verify-config", "-f", "-", *extra], input=data, capture_output=True, cwd=tor, env=env, timeout=40)
        text = r.stdout.decode("utf-8", "replace")
        warn = [l for l in text.splitlines() if "[warn]" in l or "[err]" in l]
        good = "Configuration was valid" in text
        warn = [l for l in warn if "is relative and will" not in l]
        return good, "" if good or not warn else " / ".join(l[l.index("["):] for l in warn[-2:])
    base = b"SocksPort 0\nDisableNetwork 1\n"
    ok, w = verify(base)
    row(g, "Plain text, LF", "valid", f"valid: {ok} {w}", ok)
    ok, w = verify(base.replace(b"\n", b"\r\n"))
    row(g, "Line ends CR LF", "valid", f"valid: {ok} {w}", ok)
    ok, w = verify(b"\xef\xbb\xbf" + base)
    row(g, "Byte order mark in front (UTF-8 with BOM)", "refused, so the code must not write one", f"valid: {ok} {w}", not ok, True)
    ok, w = verify(base + b"NoSuchOption 1\n")
    row(g, "An option that does not exist", "refused", f"valid: {ok} {w}", not ok, True)
    for n in (510, 511):
        long_bridge = "Bridge obfs4 192.0.2.7:443 " + "AB" * 20 + " cert=" + "x" * (n - 5)
        good = "Bridge obfs4 192.0.2.8:443 " + "AB" * 20 + " cert=" + "x" * 70 + " iat-mode=0"
        ok, w = verify((base.decode() + "ClientTransportPlugin obfs4 exec lyrebird\nUseBridges 1\n" + good + "\n" + long_bridge + "\n").encode())
        row(g, f"One good bridge and one with {n} bytes of arguments", "valid" if n == 510 else "refused as a whole (#93), the good bridge does not help", f"valid: {ok} {w}", ok == (n == 510), n == 511)
    # 200 bridges: longer than a Windows command line may be
    many = ("ClientTransportPlugin obfs4 exec lyrebird\nUseBridges 1\n" + "".join(
        f"Bridge obfs4 192.0.2.{i % 250 + 1}:{1000 + i} {'AB' * 20} cert={'x' * 70} iat-mode=0\n" for i in range(400)))
    ok, w = verify((base.decode() + many).encode())
    row(g, f"Long configuration ({len(many) // 1024} KB, over the 32 KB of a Windows command line)", "valid", f"valid: {ok} {w}", ok)
    # 3. a cut configuration: OnionHop dies while it writes
    ok, w = verify(b"DisableNetwork 1\nUseBridges 1\nSocksPort 0\n")
    row(g, "Input cut after 'UseBridges 1', before the bridges", "refused, Tor does not start without bridges", f"valid: {ok} {w}", not ok)
    ok, w = verify(b"SocksPort 0\n")
    row(g, "Input cut before 'UseBridges 1' (wrong order)", "accepted: Tor would go out directly. So DisableNetwork 1 and UseBridges 1 have to be the first lines",
        f"valid: {ok} {w}", ok, True)
    # 4. a default file of another Tor on the same computer
    if not WIN:                              # the place is below /var/tmp, where every user may write
        d = "/var/tmp/dist/tor/etc/tor"
        r = subprocess.run(["sudo", "-n", "-u", "nobody", "sh", "-c", f"umask 022; mkdir -p {d} && echo 'NoSuchOptionFromAnotherUser 1' > {d}/torrc"], capture_output=True, text=True)
        made = r.returncode == 0
        q = subprocess.run([exe, "--verify-config", "--SocksPort", "0", "--DisableNetwork", "1"], capture_output=True, cwd=tor, env=env, timeout=40)
        text = q.stdout.decode("utf-8", "replace")
        row(g, "Linux: another user ('nobody') plants the torrc in Tor's built-in place, Tor is started the way of 3.13 (options only, no -f)", "Tor reads the foreign file",
            f"file made by nobody: {made}; Tor names the foreign option: {'NoSuchOptionFromAnotherUser' in text}", made and "NoSuchOptionFromAnotherUser" in text, True)
        ok, w = verify(base, "--defaults-torrc", "none")
        row(g, "Linux: the same file is there, Tor is started with '-f -' and '--defaults-torrc none'", "not read", f"valid: {ok} {w}", ok)
        subprocess.run(["sudo", "-n", "rm", "-rf", "/var/tmp/dist"])
    if WIN:
        place = os.path.join(os.environ["APPDATA"], "tor", "torrc-defaults")
    else:
        r = subprocess.run([exe, "--verify-config", "--defaults-torrc", "/nonexistent-e4"], capture_output=True, cwd=tor, env=env, timeout=40)
        m = re.search(r'Configuration file "([^"]+)" not present', r.stdout.decode("utf-8", "replace"))
        place = None
        fact(f"Default configuration file of the bundle's Tor: {m.group(1) if m else 'not told'}")
        with open(exe, "rb") as f:
            m2 = re.search(rb"(/[\x21-\x7e]{3,200}/torrc-defaults)", f.read())
        if m2:
            place = m2.group(1).decode()
    if place:
        try:
            if WIN:
                os.makedirs(os.path.dirname(place), exist_ok=True)
                with open(place, "w") as f:
                    f.write("NoSuchOptionFromAnotherTor 1\n")
            else:
                subprocess.run(["sudo", "-n", "mkdir", "-p", os.path.dirname(place)], check=True)
                subprocess.run(["sudo", "-n", "tee", place], input=b"NoSuchOptionFromAnotherTor 1\n", stdout=subprocess.DEVNULL, check=True)
                subprocess.run(["sudo", "-n", "chmod", "-R", "a+rX", os.path.dirname(place)], check=True)
            ok, w = verify(base)
            row(g, "A 'torrc-defaults' of another Tor lies in Tor's default place", "it is read too, so '-f -' alone is not enough", f"place {place}; valid: {ok} {w}", not ok, True)
            ok, w = verify(base, "--defaults-torrc", "none")
            row(g, "The same with '--defaults-torrc none' (a file that does not exist)", "not read", f"valid: {ok} {w}", ok)
        except (OSError, subprocess.CalledProcessError) as e:
            row(g, "A 'torrc-defaults' of another Tor", "can be planted", f"{type(e).__name__}", None)
        finally:
            if WIN:
                try:
                    os.remove(place)
                except OSError:
                    pass
            else:
                subprocess.run(["sudo", "-n", "rm", "-f", place])
    else:
        row(g, "A 'torrc-defaults' of another Tor", "place known", "no such path found in the program", None)


def case_reload():
    """What a reload does when the configuration came through standard input, which is empty by then."""
    g = "A. Configuration through standard input"
    b = [f"obfs4 192.0.2.8:443 {'CD' * 20} cert={'y' * 70} iat-mode=0"]
    how = ["SIGNAL RELOAD"] + ([] if WIN else ["kill -HUP"])
    for way in how:
        for guard in (True, False):
            t = Tor(f"reload-{'guard' if guard else 'plain'}-{'hup' if 'HUP' in way else 'signal'}", TORDIRS["main"],
                    new_data_dir(ROOTS["main"], f"data-reload-{guard}-{'h' if 'HUP' in way else 's'}", False),
                    [PLUGIN, *bridge_conf(b)], start=False)
            if not guard:
                t.config = t.config.replace(b"__ReloadTorrcOnSIGHUP 0\n", b"")
            t.start()
            c = t.control()
            if not c:
                row(g, f"{way}, __ReloadTorrcOnSIGHUP {'0' if guard else 'not set'}", "starts", "no control port", False)
                continue
            before = c.conf("UseBridges")
            if "HUP" in way:
                os.kill(t.proc.pid, 1)
            else:
                c.cmd("SIGNAL RELOAD")
            time.sleep(3)
            alive = t.watch.alive()
            after = c.conf("UseBridges") if alive and not c.closed else None
            log = [l[l.index("["):] for _, l in t.log if "[err]" in l or "[warn]" in l][-2:]
            seen = f"UseBridges before {before}, after {after}; Tor {'runs' if alive else 'has ended'}; {log}"
            if guard:
                row(g, f"{way}, __ReloadTorrcOnSIGHUP 0", "Tor keeps running with its bridges", seen, alive and after == ["1"])
            else:
                row(g, f"{way}, __ReloadTorrcOnSIGHUP not set", "Tor reads the empty input: ends or loses its bridges", seen, (not alive) or after != ["1"], True)
            save_tor(t)
            t.stop()


# ---------------------------------------------------------------- B: paths
def short_path(p):
    buf = ctypes.create_unicode_buffer(1024)
    n = ctypes.windll.kernel32.GetShortPathNameW(p, buf, 1024)
    return buf.value if n else None


def try_launch(name, tor_dir, exec_path, cwd=None, encoding=None, full=False, data=None):
    """Does Tor get the transport program running? With full: also to 100 % through obfs4 bridges."""
    b = pick("obfs4", 10, name) if full else [f"obfs4 192.0.2.9:443 {'CD' * 20} cert={'y' * 70} iat-mode=0"]
    d = data or new_data_dir(ROOTS["plain"], "data-" + name, full)
    geo = cwd is None
    t = Tor(name, tor_dir, d, [f"ClientTransportPlugin obfs4 exec {exec_path}", *bridge_conf(b)], cwd=cwd, encoding=encoding, geoip=geo)
    if not t.control():
        w = t.warnings(2)
        save_tor(t)
        return False, None, f"Tor did not start: {w}", t
    t.network_on()
    e = t.ctl.wait_event(lambda x: x.startswith("TRANSPORT_LAUNCHED"), 20)
    done = t.wait_done(110) if e and full else None
    kids = [n for _, n in children(t.proc.pid)]
    w = [l[l.index("["):] for l in t.warnings(2)]
    save_tor(t)
    seen = f"started: {'yes' if e else 'no'}, child programs: {kids}" + (f", 100 % after {done:.0f} s" if done else ", no 100 %" if full else "") + ("" if e else f"; {w}")
    return bool(e), done, seen, t


def case_paths():
    g = "B. Paths of the programs"
    jobs = []

    def job(case, expected, good, *a, counter=False, **k):
        def run():
            try:
                ok, done, seen, t = try_launch(*a, **k)
                t.stop()
                hit = ok and (done is not None or not k.get("full"))
                row(g, case, expected, seen, hit == good, counter)
            except Exception as e:  # noqa: BLE001
                row(g, case, expected, f"script error {type(e).__name__}: {e}", False)
        th = threading.Thread(target=run)
        th.start()
        jobs.append(th)

    names = {"plain": "no blank", "blank": "a blank", "umlaut": "a blank and German letters", "other": "a blank, Cyrillic and Chinese letters"}
    for k, text in names.items():
        job(f"Folder with {text}, relative path, work folder = Tor's folder", "starts, 100 %", True, "rel-" + k, TORDIRS[k], LYREBIRD, full=True)
    for k in ("plain", "umlaut", "other", "blank"):
        p = os.path.join(TORDIRS[k], LYREBIRD)
        if k == "plain":
            job("Full path, folder without blank", "starts", True, "abs-plain", TORDIRS[k], p)
        elif k == "blank":
            job("Full path with a blank, no quotes", "Linux: does not start; Windows: starts, because Windows tries the pieces one after the other", WIN, "abs-blank", TORDIRS[k], p, counter=not WIN)
            job("Full path with a blank, in quotes", "does not start", False, "abs-blank-quoted", TORDIRS[k], '"' + p + '"', counter=True)
            job("Relative path, but another work folder", "Linux: does not start; Windows: starts (looks in Tor's folder first)", WIN,
                "rel-othercwd", TORDIRS[k], LYREBIRD, cwd=ROOTS["plain"])
            if WIN:
                s = short_path(p)
                job(f"Full path in the short 8.3 form ({'has one' if s and ' ' not in s else 'none on this disk'})", "starts", True, "abs-83", TORDIRS[k], s or p)
                job("Relative path with a forward slash", "starts", True, "rel-fwd", TORDIRS[k], "pluggable_transports/lyrebird.exe")
                job("Relative path without .exe", "starts (Windows adds it)", True, "rel-noexe", TORDIRS[k], "pluggable_transports\\lyrebird")
        else:
            q = os.path.join(NOBLANK[k], LYREBIRD)
            if WIN and k == "umlaut":
                job("Full path with a German letter, written in the Windows code page", "starts", True, "abs-umlaut-ansi", NOBLANK[k], q)
                job("Full path with a German letter, written as UTF-8", "does not start", False, "abs-umlaut-utf8", NOBLANK[k], q, encoding="utf-8", counter=True)
            else:
                job(f"Full path with {'German' if k == 'umlaut' else 'Cyrillic'} letters, no blank, written as {'the code page' if WIN else 'UTF-8'}",
                    "does not start" if WIN else "starts", not WIN, f"abs-{k}", NOBLANK[k], q, counter=WIN)
    for th in jobs:
        th.join()
    if WIN:                                  # why the unquoted path is no solution: the first piece wins
        trap = os.path.join(WORK, "Onion.exe")
        shutil.copy2(os.path.join(os.environ["SystemRoot"], "System32", "whoami.exe"), trap)
        ok, _, seen, t = try_launch("abs-blank-trap", TORDIRS["blank"], os.path.join(TORDIRS["blank"], LYREBIRD))
        t.stop()
        os.remove(trap)
        row(g, "The same path while another program lies at ...\\Onion.exe", "Tor starts that other program, so this way is unsafe", seen, not ok, True)


def case_data_dirs():
    g = "C. DataDirectory"
    base = os.path.join(WORK, "datadirs")
    os.makedirs(base, exist_ok=True)
    acp = ctypes.windll.kernel32.GetACP() if WIN else None
    if WIN:
        fact(f"Windows code page of this machine: {acp}. Short 8.3 names on C: {'yes' if (short_path(TORDIRS['blank']) or ' ').find(' ') < 0 else 'no'}.")

    def one(case, folder, line, encoding, good, expected, cwd=None, counter=False, link=None):
        real = os.path.join(base, folder)
        before = set(os.listdir(base))
        t = Tor("dir-" + re.sub(r"\W+", "-", case)[:40], TORDIRS["plain"], None, [], data_line=line, encoding=encoding, cwd=cwd, geoip=cwd is None)
        started = t.control(8) is not None
        time.sleep(0.7)
        inside = sorted(os.listdir(real)) if os.path.isdir(real) else []
        extra = sorted(set(os.listdir(base)) - before - {folder})
        w = [l[l.index("["):] for l in t.warnings(1)] if not started else ""
        t.stop()
        ok = started and "state" in inside or started and "lock" in inside
        row(g, case, expected, f"Tor started: {'yes' if started else 'no'}, files in the right folder: {len(inside)}, wrong folders made: {extra} {w}", ok == good, counter)

    def p(folder):
        return os.path.join(base, folder)
    utf, ansi = "utf-8", path_encoding()
    one("A blank, no quotes", "Tor data one", f"DataDirectory {p('Tor data one')}", ansi, True, "works (value goes to the end of the line)")
    one("A blank, quoted, backslashes doubled", "Tor data two", "DataDirectory " + quoted(p("Tor data two")), ansi, True, "works")
    if WIN:
        one("A blank, quoted, forward slashes", "Tor data three", 'DataDirectory "' + p("Tor data three").replace("\\", "/") + '"', ansi, True, "works")
    one("'#' in the name, no quotes", "Data C#1 x", f"DataDirectory {p('Data C#1 x')}", ansi, False, "wrong folder: '#' starts a comment", counter=True)
    one("'#', '%' and an apostrophe in the name, quoted", "Data C#2 100% it's", "DataDirectory " + quoted(p("Data C#2 100% it's")), ansi, True, "works")
    one("German letters, quoted, " + ("Windows code page" if WIN else "UTF-8"), "Größe Daten", "DataDirectory " + quoted(p("Größe Daten")), ansi, True, "works")
    other = "Лук 洋葱"
    if WIN:
        one("German letters, quoted, UTF-8", "Größe Zwei", "DataDirectory " + quoted(p("Größe Zwei")), utf, False, "wrong folder name", counter=True)
        one("Cyrillic and Chinese letters, code page", other + " a", "DataDirectory " + quoted(p(other + " a")), ansi, False, "does not work: the letters do not exist in the code page", counter=True)
        one("Cyrillic and Chinese letters, UTF-8", other + " b", "DataDirectory " + quoted(p(other + " b")), utf, False, "does not work", counter=True)
        os.makedirs(p(other + " c"))
        s = short_path(p(other + " c"))
        ascii_short = bool(s) and s.isascii()
        one(f"Cyrillic and Chinese letters, short 8.3 path ({'exists' if ascii_short else 'none'})", other + " c", "DataDirectory " + quoted(s or p("none")), ansi, True, "works where the disk has short names")
        os.makedirs(p(other + " d"))
        one("Cyrillic and Chinese letters, relative path from a work folder there", other + " d", "DataDirectory .", ansi, True, "works", cwd=p(other + " d"))
        os.makedirs(p(other + " e"))
        r = subprocess.run(["cmd", "/c", "mklink", "/J", os.path.join(WORK, "junction"), p(other + " e")], capture_output=True)
        one(f"Cyrillic and Chinese letters, through a junction with a plain name (made: {r.returncode == 0})", other + " e", "DataDirectory " + quoted(os.path.join(WORK, "junction")), ansi, True, "works")
    else:
        one("Cyrillic and Chinese letters, quoted, UTF-8", other + " a", "DataDirectory " + quoted(p(other + " a")), utf, True, "works")
        os.makedirs(p(other + " d"), mode=0o700)
        one("Relative path from a work folder there", other + " d", "DataDirectory .", utf, True, "works", cwd=p(other + " d"))
    if WIN:
        case_all_relative(g)
    # geoip next to tor in a folder with such letters, given as a relative path
    for k in ("umlaut", "other"):
        t = Tor("geoip-" + k, TORDIRS[k], new_data_dir(ROOTS["plain"], "data-geoip-" + k, False), [])
        c = t.control()
        v = c.info("ip-to-country/8.8.8.8") if c else None
        row(g, f"'GeoIPFile geoip' (relative), Tor's folder with {'German' if k == 'umlaut' else 'Cyrillic and Chinese'} letters", "country of 8.8.8.8 is us", f"{v}", v == "us")
        t.stop()


def case_all_relative(g):
    """Windows, letters outside the code page: work folder = data folder, every path relative, nothing but ASCII in the text."""
    for trap in (False, True):
        d = new_data_dir(ROOTS["other"], "Daten Лук 洋葱" + (" 2" if trap else ""), True)
        if trap:                             # another program with the same relative path below the work folder
            os.makedirs(os.path.join(d, "pluggable_transports"))
            shutil.copy2(os.path.join(os.environ["SystemRoot"], "System32", "whoami.exe"), os.path.join(d, LYREBIRD))
        lines = pick("obfs4", 10, "rel" + str(trap))
        USED.extend(lines)
        geo = [f"{k} " + quoted(os.path.relpath(os.path.join(TORDIRS["other"], n), d)) for k, n in (("GeoIPFile", "geoip"), ("GeoIPv6File", "geoip6"))]
        t = Tor("all-relative" + ("-trap" if trap else ""), TORDIRS["other"], None, [f"ClientTransportPlugin obfs4 exec {LYREBIRD}", *geo, "ControlPortWriteToFile port.txt", *bridge_conf(lines)],
                data_line="DataDirectory .", cwd=d, geoip=False)
        c = t.control(30)
        if not c:
            row(g, "Everything relative", "", f"Tor did not start {t.warnings()}", False)
            continue
        t.network_on()
        done = t.wait_done(110)
        country = c.info("ip-to-country/8.8.8.8")
        there = sorted(n for n in os.listdir(d) if n in ("state", "lock", "port.txt", "cached-certs"))
        kids = [n for _, n in children(t.proc.pid)]
        save_tor(t)
        t.stop()
        row(g, "Another program lies at the same relative path below the work folder" if trap else
            "Tor's folder and data folder with Cyrillic and Chinese letters: work folder = data folder, 'DataDirectory .', GeoIP files as ..\\ paths, program relative to Tor's folder",
            "Tor's own lyrebird wins" if trap else "100 %, the text for Tor has only ASCII letters",
            f"text is ASCII: {t.config.isascii()}, 100 % after {done and round(done)} s, 8.8.8.8 is {country}, files in the data folder: {there}, child programs {kids}",
            bool(done) and country == "us" and t.config.isascii() and "port.txt" in there)


# ---------------------------------------------------------------- D: transports
def answered(t):
    """How many bridges of each kind gave Tor their descriptor."""
    out = {}
    text = "\n".join(l for _, l in t.log)
    for kind in BRIDGES:
        ids = {fp for b in BRIDGES[kind] for fp in re.findall(r" ([0-9A-F]{40})\b", b)[:1]}
        out[kind] = sum(1 for fp in ids if re.search(r"new bridge descriptor.*\$" + fp, text))
    return {k: v for k, v in out.items() if v}


def case_transport(kind, tries, limit, count=12):
    g = "D. Transports, each alone through the bundled lyrebird"
    text = []
    for i in range(tries):
        lines = pick(kind, count, i)
        t = Tor(f"transport-{kind}-{i + 1}", TORDIRS["main"], new_data_dir(ROOTS["main"], f"data {kind} {i}", False),
                [f"ClientTransportPlugin {kind} exec {LYREBIRD}", *bridge_conf(lines)])
        USED.extend(lines)
        if not t.control():
            text.append(f"try {i + 1}: Tor did not start {t.warnings(1)}")
            continue
        t.network_on()
        done = t.wait_done(limit)
        if done is None:
            text.append(f"try {i + 1}: {t.progress()} % after {limit} s, bridges given {len(lines)}, answered {sum(answered(t).values())}")
            save_tor(t)
            t.stop()
            continue
        ok, ip = is_tor(t.socks_port())
        time.sleep(4)
        n = len({m.group(1) for _, l in t.log for m in [re.search(r"new bridge descriptor.*\$([0-9A-F]{40})", l)] if m})
        kids = [x for _, x in children(t.proc.pid)]
        env_hit = environment_hits(t, lines)
        files = files_with(t.data_dir, lines)
        logs = sum(1 for _, l in t.log if any(x in l for b in lines for x in bridge_needles(b)))
        save_tor(t)
        a, b = t.stop()
        files = sorted(set(files) | set(files_with(t.data_dir, lines)))
        text.append(f"try {i + 1}: 100 % after {done:.0f} s, bridges given {len(lines)}, answered {n}, check.torproject.org IsTor {ok}, child programs {kids}")
        row(g, kind, "100 % and real data through Tor", "; ".join(text), ok is True)
        row(g, f"{kind}: stop with SIGNAL HALT", "Tor and lyrebird gone in 10 s", f"Tor {a and round(a, 1)} s, both {b and round(b, 1)} s", a is not None and b is not None and b < 10)
        LEAKS.append((kind, env_hit, files, logs))
        return
    row(g, kind, "100 % and real data through Tor", "; ".join(text), False)


def environment_hits(t, lines):
    if WIN:
        return None
    n = 0
    for p, _ in children(t.proc.pid) + [(t.proc.pid, "tor")]:
        try:
            with open(f"/proc/{p}/environ", "rb") as f:
                e = f.read().decode("utf-8", "replace")
            n += any(x in e for b in lines for x in bridge_needles(b)) or t.password in e
        except OSError:
            pass
    return n


def files_with(folder, lines):
    needles = []
    for b in lines:
        for x in bridge_needles(b):
            kind = "address" if x in b.split()[1] else "fingerprint" if re.fullmatch(r"[0-9A-Fa-f]{40}", x) else "cert or url"
            needles.append((x.encode(), kind))
    out = []
    for r, _, fs in os.walk(folder):
        for n in fs:
            try:
                with open(os.path.join(r, n), "rb") as f:
                    d = f.read()
                hit = sorted({k for x, k in needles if x in d})
                if hit:
                    out.append(f"{n} ({', '.join(hit)})")
            except OSError:
                pass
    return sorted(out)


def case_multi():
    g = "E. Several kinds in one Tor"
    ob, wt, sn, mk = pick("obfs4", 6, "m"), pick("webtunnel", 6, "m"), pick("snowflake", 2, "m"), pick("meek_lite", 1, "m")
    lines = ob + wt + sn + mk
    USED.extend(lines)
    t = Tor("multi-one-line", TORDIRS["main"], new_data_dir(ROOTS["main"], "data multi", True), [PLUGIN, *bridge_conf(lines)])
    if t.control():
        t.network_on()
        done = t.wait_done(150)
        time.sleep(25)
        kinds = [e.split()[2] for _, e in t.ctl.events if e.startswith("TRANSPORT_LAUNCHED")]
        a = answered(t)
        kids = [n for _, n in children(t.proc.pid)]
        row(g, "One ClientTransportPlugin line for obfs4, webtunnel, snowflake and meek_lite, 15 bridges of all kinds", "100 %, one lyrebird, more than one kind answers",
            f"100 % after {done and round(done)} s, started kinds {sorted(kinds)}, child programs {kids}, answered per kind {a}", bool(done) and len(kids) == 1 and len(a) >= 2)
        # change the kind without a new Tor
        s0 = len(t.ctl.events)
        only = pick("webtunnel", 8, "switch")
        USED.extend(only)
        code, lines_ = t.ctl.cmd("SETCONF " + " ".join(f'Bridge="{b}"' for b in only))
        time.sleep(1)
        t0 = time.time()
        res = (None, "")
        while time.time() - t0 < 60 and res[0] is not True:
            res = is_tor(t.socks_port(), 1, timeout=25)
        row(g, "Other bridges into the running Tor (SETCONF Bridge=...), all of them webtunnel", "accepted, data flows again", f"answer {code} {lines_[0] if code != '250' else ''}, data after {time.time() - t0:.0f} s: {res[0]}", code == "250" and res[0] is True)
        save_tor(t)
        t.stop()
    else:
        row(g, "One line for all kinds", "starts", str(t.warnings()), False)
    # separate lines with the same program, only the start
    t = Tor("multi-lines", TORDIRS["main"], new_data_dir(ROOTS["main"], "data multi 2", True),
            [f"ClientTransportPlugin {k} exec {LYREBIRD}" for k in ("obfs4", "webtunnel", "snowflake")] + bridge_conf(ob[:3] + wt[:3] + sn[:1]))
    if t.control():
        t.network_on()
        done = t.wait_done(120)
        kinds = [e.split()[2] for _, e in t.ctl.events if e.startswith("TRANSPORT_LAUNCHED")]
        kids = [n for _, n in children(t.proc.pid)]
        row(g, "Three lines, one per kind, same program", "100 %, Tor joins them to one lyrebird", f"100 % after {done and round(done)} s, started kinds {sorted(kinds)}, child programs {kids}", bool(done))
        t.stop()
    # one kind dead, one alive
    cert = re.search(r"cert=(\S+)", ob[0]).group(1)
    dead = [f"obfs4 192.0.2.{i}:443 {os.urandom(20).hex().upper()} cert={cert} iat-mode=0" for i in (11, 12, 13, 14)]
    t = Tor("multi-dead", TORDIRS["main"], new_data_dir(ROOTS["main"], "data multi 3", True), [PLUGIN, *bridge_conf(dead + wt)])
    if t.control():
        t.network_on()
        done = t.wait_done(120)
        row(g, "Four dead obfs4 bridges first, then six webtunnel bridges", "100 % anyway", f"100 % after {done and round(done)} s, answered per kind {answered(t)}", bool(done))
        save_tor(t)
        t.stop()
    t = Tor("multi-all-dead", TORDIRS["main"], new_data_dir(ROOTS["main"], "data multi 4", True), [PLUGIN, *bridge_conf(dead)])
    if t.control():
        t.network_on()
        done = t.wait_done(40)
        row(g, "Only the four dead bridges", "never 100 %", f"{t.progress()} % after 40 s", done is None, True)
        t.stop()


# ---------------------------------------------------------------- F: control port
def case_control():
    g = "F. Control port login"
    d = new_data_dir(ROOTS["main"], "data control", False)
    t = Tor("control", TORDIRS["main"], d, ["CookieAuthentication 1", "ControlPortWriteToFile " + quoted(os.path.join(d, "control-port"))])
    if not t.control(auth=False):
        row(g, "start", "control port opens", str(t.warnings()), False)
        return

    def ask(auth, question="GETINFO version"):
        c = Control(t.control_port)
        a = c.cmd(auth) if auth else ("-", ["none"])
        q = c.cmd(question)
        c.close()
        return a, q
    a, q = ask(None)
    row(g, "Question without login", "refused", f"{q}", q[0] not in ("250",), True)
    a, q = ask('AUTHENTICATE "wrong"')
    row(g, "Wrong password", "refused with 515", f"{a}, then {q}", a[0] == "515" and q[0] != "250", True)
    a, q = ask(f'AUTHENTICATE "{t.password}"')
    row(g, "Password whose hash came through standard input (HashedControlPassword)", "250", f"{a}, {q}", a[0] == q[0] == "250")
    a, q = ask("AUTHENTICATE " + "00" * 32)
    row(g, "Wrong cookie", "refused with 515", f"{a}", a[0] == "515", True)
    cookie = os.path.join(d, "control_auth_cookie")
    data = open(cookie, "rb").read() if os.path.exists(cookie) else b""
    a, q = ask("AUTHENTICATE " + data.hex())
    row(g, "Cookie file from a folder with a blank and other letters", "250", f"cookie {len(data)} bytes, {a}, {q}", a[0] == q[0] == "250")
    a, q = ask(None, "PROTOCOLINFO 1")
    m = re.search(r'METHODS=(\S+)(?: COOKIEFILE="([^"]*)")?', " ".join(q[1]))
    row(g, "PROTOCOLINFO", "tells the methods and the cookie's path", f"methods {m and m.group(1)}, path readable as it is: {bool(m and m.group(2) and os.path.exists(m.group(2)))}", None)
    pf = os.path.join(d, "control-port")
    row(g, "Where the port number comes from", "log line on standard output and ControlPortWriteToFile agree",
        f"log {t.control_port}, file {open(pf).read().strip() if os.path.exists(pf) else 'missing'}", os.path.exists(pf) and str(t.control_port) in open(pf).read())
    c = Control(t.control_port)
    c.cmd(f'AUTHENTICATE "{t.password}"')
    code, back = c.cmd("GETCONF HashedControlPassword")
    row(g, "Does Tor hand the hash out again", "only after login", f"{code}, hash shown: {t.hash in ' '.join(back)}", None)
    t.ctl = c
    t.stop()


# ---------------------------------------------------------------- G: owner
def case_owner():
    g = "G. OnionHop is killed"
    variants = {
        "only __OwningControllerProcess": dict(owner_pid=True, take_ownership=False, job_object=False),
        "only TAKEOWNERSHIP": dict(owner_pid=False, take_ownership=True, job_object=False),
        "both": dict(owner_pid=True, take_ownership=True, job_object=False),
        "neither": dict(owner_pid=False, take_ownership=False, job_object=False),
    }
    if not WIN:
        variants["only __OwningControllerProcess, and whoever started OnionHop never collects the dead process (zombie)"] = dict(owner_pid=True, take_ownership=False, job_object=False)
    if WIN:
        variants["only the job object of 3.13"] = dict(owner_pid=False, take_ownership=False, job_object=True)
    ths = []

    def run(name, v):
        try:
            tag = re.sub(r"\W+", "-", name)[:36] + ("-z" if "zombie" in name else "")
            answer = os.path.join(WORK, f"answer-{tag}.json")
            jobfile = os.path.join(WORK, f"job-{tag}.json")
            d = new_data_dir(ROOTS["main"], "data owner " + tag, True)
            lines = pick("obfs4", 4, name)
            USED.extend(lines)
            json.dump({"tor": os.path.join(TORDIRS["main"], "tor" + EXE), "tor_dir": TORDIRS["main"], "answer": answer, "close_control": False,
                       "lines": ["DataDirectory " + quoted(d), PLUGIN, *bridge_conf(lines)], **v}, open(jobfile, "w", encoding="utf-8"))
            p = subprocess.Popen([sys.executable, os.path.join(HERE, "parent.py"), jobfile], stdin=subprocess.DEVNULL)
            for _ in range(600):
                if os.path.exists(answer) or p.poll() is not None:
                    break
                time.sleep(0.1)
            a = json.load(open(answer, encoding="utf-8"))
            os.remove(jobfile)
            time.sleep(3)
            tor = Watch(a["pid"])
            kids = [(Watch(x), n) for x, n in children(a["pid"])]
            real_parent = Watch(a["parent"])        # with a venv launcher the real one can be a child
            if not tor.alive() or not kids:
                row(g, name, "Tor and lyrebird run before", f"Tor alive {tor.alive()}, children {len(kids)}, {a}", False)
                return
            real_parent.kill()
            t0 = time.time()
            if "zombie" not in name:
                threading.Thread(target=p.wait, daemon=True).start()
            tg = tor.wait_gone(25)
            kg = [k.wait_gone(max(0.05, 25 - (time.time() - t0))) for k, _ in kids]
            total = time.time() - t0
            left = [n for k, n in kids if k.alive()] + (["tor"] if tor.alive() else [])
            for k, _ in kids:
                k.kill()
            seen = f"Tor gone after {'more than 25' if tg is None else round(tg, 1)} s, lyrebird {'more than 25' if None in kg else 'with it, all gone after ' + str(round(total, 1))} s, left: {left}"
            if name == "neither":
                row(g, name, "Tor and lyrebird stay behind", seen, tg is None, True)
                tor.kill()
            else:
                tor.kill()
                good = tg is not None and None not in kg and total <= 20
                if "zombie" in name:
                    row(g, name, "Tor stays: for Tor a zombie still lives", seen, not good, True)
                else:
                    row(g, name, "no Tor and no lyrebird after 20 s", seen, good)
        except Exception as e:  # noqa: BLE001
            row(g, name, "", f"script error {type(e).__name__}: {e}", False)
    for n, v in variants.items():
        th = threading.Thread(target=run, args=(n, v))
        th.start()
        ths.append(th)

    # Tor itself is killed hard: does lyrebird go?
    lines = pick("obfs4", 4, "hard")
    USED.extend(lines)
    t = Tor("tor-killed", TORDIRS["main"], new_data_dir(ROOTS["main"], "data hard", True), [PLUGIN, *bridge_conf(lines)])
    if t.control():
        t.network_on()
        t.ctl.wait_event(lambda x: x.startswith("TRANSPORT_LAUNCHED"), 20)
        time.sleep(2)
        kids = [Watch(p) for p, _ in children(t.proc.pid)]
        t.watch.kill()
        t0 = time.time()
        kg = [k.wait_gone(20) for k in kids]
        row(g, "Tor itself is killed hard", "lyrebird ends by itself", f"lyrebird programs {len(kids)}, gone after {[x if x is None else round(x, 1) for x in kg]} s", bool(kids) and None not in kg)
        for k in kids:
            k.kill()
    # the owner does not exist
    t = Tor("owner-gone", TORDIRS["main"], new_data_dir(ROOTS["main"], "data ghost", False), ["__OwningControllerProcess 4000000"])
    gone = t.watch.wait_gone(20)
    row(g, "__OwningControllerProcess names a process that does not exist", "Tor ends by itself", f"gone after {gone and round(gone, 1)} s", gone is not None)
    t.watch.kill()
    for th in ths:
        th.join()


# ---------------------------------------------------------------- H + I: streams, exits; a direct Tor
def new_streams(ctl, start):
    return [(a, e) for a, e in list(ctl.events)[start:] if e.startswith("STREAM ") and " NEW " in e]


def field(event, key):
    m = re.search(rf'{key}=("(?:[^"\\]|\\.)*"|\S+)', event)
    return m.group(1).strip('"') if m else None


def case_streams():
    g = "H. Tunnel check through Tor's stream events"
    t = Tor("streams", TORDIRS["main"], new_data_dir(ROOTS["main"], "data streams", True), [])
    c = t.control()
    if not c:
        row(g, "start", "", str(t.warnings()), False)
        return
    t.network_on()
    done = t.wait_done(90)
    row(g, "Direct Tor", "100 %", f"{done and round(done)} s", bool(done))
    port = t.socks_port()
    # 1. one request with a login
    s0 = len(c.events)
    note = {}
    t0 = time.time()
    code = None
    try:
        code, _ = https_get("check.torproject.org", "/api/ip", port, "check-a1", "p1", note=note)
    except (OSError, SocksError) as e:
        code = f"{type(e).__name__}"
    ev = [(a, e) for a, e in new_streams(c, s0) if field(e, "SOCKS_USERNAME") == "check-a1"]
    row(g, "One request with its own SOCKS login", "event 'STREAM ... NEW' with that login, the target name and the port of the asking program",
        f"HTTP {code}, events {len(ev)}, first after {ev and round(ev[0][0] - t0, 2)} s, SOURCE_ADDR is ours: {bool(ev) and field(ev[0][1], 'SOURCE_ADDR') == '127.0.0.1:%d' % note['local']}, target: {ev and ev[0][1].split()[4]}",
        len(ev) == 1 and field(ev[0][1], "SOURCE_ADDR") == f"127.0.0.1:{note['local']}" and "check.torproject.org:443" in ev[0][1])
    if ev:
        fact("Example of the event: 650 " + ev[0][1])
    # 2. two at the same moment to the same place
    s0 = len(c.events)
    notes = {u: {} for u in ("app-one", "app-two", "")}
    ths = [threading.Thread(target=lambda u=u: quiet(https_get, "check.torproject.org", "/api/ip", port, u or None, "x", note=notes[u])) for u in notes]
    [x.start() for x in ths]
    [x.join() for x in ths]
    got = {}
    for _, e in new_streams(c, s0):
        got[field(e, "SOURCE_ADDR")] = field(e, "SOCKS_USERNAME")
    want = {f"127.0.0.1:{n.get('local')}": (u or None) for u, n in notes.items()}
    row(g, "Three requests at once to the same place: login one, login two, no login", "each event names the right login", f"right: {sum(got.get(k, 'x') == v for k, v in want.items())} of 3", all(got.get(k, "x") == v for k, v in want.items()))
    circ = {}
    for _, e in list(c.events)[s0:]:
        if e.startswith("STREAM ") and " SUCCEEDED " in e:
            circ[field(e, "SOCKS_USERNAME")] = e.split()[3]
    row(g, "The same three: circuits", "three different ones (E5 tests this in depth)", f"{len(set(circ.values()))} different", len(set(circ.values())) == 3)
    # 3. a request beside Tor
    s0 = len(c.events)
    code = quiet(lambda: https_get("check.torproject.org", "/api/ip")[0])
    time.sleep(8)
    user = [e for _, e in new_streams(c, s0) if "PURPOSE=USER" in e]
    row(g, "A request that goes past Tor", "no event", f"HTTP {code}, user events in 8 s: {len(user)}", not user and code == 200, True)
    # 4. targets that need no server on the internet
    for name, host, p in (("a name that cannot exist (.invalid)", f"c{os.urandom(5).hex()}.invalid", 80), ("a private address", "10.11.12.13", 81),
                          ("an address reserved for documents", "192.0.2.1", 81), ("a made-up .onion name", "a" * 16 + ".onion", 80),
                          ("a well-formed .onion name without a service", new_onion_name(), 80), ("the Tor Project's own .onion name", "2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion", 80), ("the name 'localhost'", "localhost", 81)):
        s0 = len(c.events)
        t0 = time.time()
        r = quiet(socks_open, port, host, p, "check-b2", "x", 25)
        dt = time.time() - t0
        time.sleep(0.3)
        ev = [(a, e) for a, e in new_streams(c, s0) if field(e, "SOCKS_USERNAME") == "check-b2"]
        sent = [e for _, e in list(c.events)[s0:] if e.startswith("STREAM ") and " SENTCONNECT " in e and field(e, "SOCKS_USERNAME") == "check-b2"]
        row(g, f"Request to {name}", "is there an event, does anything leave", f"NEW event: {'yes, after ' + str(round((ev[0][0] - t0) * 1000)) + ' ms' if ev else 'no'}; sent to an exit: {'yes' if sent else 'no'}; answer after {dt:.1f} s: {'connected' if isinstance(r, socket.socket) else r}", None)
        if isinstance(r, socket.socket):
            r.close()
    # 5. the list instead of the events
    s = quiet(socks_open, port, "check.torproject.org", 443, "check-c3", "x", 40)
    lst = c.info("stream-status") or ""
    row(g, "GETINFO stream-status while a connection is open", "one line per connection, but no login", f"lines: {lst.splitlines()}, login in it: {'check-c3' in lst}", " SUCCEEDED " in lst and "check-c3" not in lst)
    if isinstance(s, socket.socket):
        s.close()
    # 6. a login with signs that need escaping
    s0 = len(c.events)
    quiet(socks_open, port, "192.0.2.1", 81, 'we"ird\\x ü', "x", 5)
    ev = [e for _, e in new_streams(c, s0) if "192.0.2.1:81" in e]
    shown = re.search(r"SOCKS_USERNAME=.*? SOCKS_PASS", ev[0]).group(0)[:-11] if ev else "no event"
    row(g, "Login with a quote, a backslash, a blank and ü", "escaped in the event", shown, shown == 'SOCKS_USERNAME="we\\"ird\\\\x \\303\\274"')
    save_tor(t)
    case_exits(t)
    t.stop()


def quiet(f, *a, **k):
    try:
        return f(*a, **k)
    except (OSError, SocksError, ValueError, IndexError, RuntimeError) as e:
        return str(e)[:80] or type(e).__name__


def exit_country(t, user, timeout=45):
    """Country of the last relay of the circuit that carried one request with this login, and how long it took."""
    c = t.ctl
    s0 = len(c.events)
    t0 = time.time()
    r = quiet(socks_open, t.socks_port(), "check.torproject.org", 443, user, "x", timeout)
    dt = time.time() - t0
    if not isinstance(r, socket.socket):
        return None, dt, r
    e = c.wait_event(lambda x: x.startswith("STREAM ") and " SUCCEEDED " in x and field(x, "SOCKS_USERNAME") == user, 5, s0)
    r.close()
    if not e:
        return None, dt, "no event"
    cid = e[1].split()[3]
    for l in (c.info("circuit-status") or "").splitlines():
        if l.startswith(cid + " "):
            fp = re.findall(r"\$([0-9A-F]{40})", l)
            ns = c.info("ns/id/" + fp[-1]) or ""
            m = re.search(r"\nr \S+ \S+ (?:\S+ )?\S+ \S+ (\d+\.\d+\.\d+\.\d+)", "\n" + ns)
            kind = re.search(r"PURPOSE=(\S+)", l)
            return (c.info("ip-to-country/" + m.group(1)) if m else "?"), dt, kind.group(1) if kind else "?"
    return None, dt, "circuit gone"


def case_exits(t):
    g = "I. Another exit country while connected"
    c = t.ctl
    first = exit_country(t, "x0")
    row(g, "Without a choice", "some country", f"{first[0]} after {first[1]:.1f} s", first[0] is not None)
    # a connection that stays open across the change
    h0 = len(c.events)
    held = quiet(socks_open, t.socks_port(), "check.torproject.org", 443, "held", "x", 40)
    tls = None
    if isinstance(held, socket.socket):
        tls = quiet(ssl.create_default_context().wrap_socket, held, server_hostname="check.torproject.org")
        tls = tls if isinstance(tls, ssl.SSLSocket) else None

    def ask():
        """One request on the held connection, which stays open after it."""
        try:
            tls.sendall(b"GET /api/ip HTTP/1.1\r\nHost: check.torproject.org\r\nUser-Agent: curl/8\r\n\r\n")
            data = b""
            while b"\r\n\r\n" not in data or b"}" not in data:
                x = tls.recv(4096)
                if not x:
                    return "closed"
                data += x
            return int(data.split(b" ")[1])
        except (OSError, AttributeError, ValueError) as e:
            return type(e).__name__
    answers = [ask()]
    time.sleep(3)
    answers.append(ask())
    for cc in ("de", "nl", "us"):
        code, _ = c.cmd(f"SETCONF ExitNodes={{{cc}}} StrictNodes=1")
        same = exit_country(t, "x0")
        more = [exit_country(t, f"{cc}{i}")[0] for i in range(3)]
        row(g, f"SETCONF ExitNodes={{{cc}}} StrictNodes=1", "the next connection leaves there, also with a login that had a circuit before",
            f"answer {code}; old login: {same[0]} after {same[1]:.1f} s; three new logins: {more} (how often it goes wrong: see I2)", code == "250" and same[0] in (cc, None) or None)
        answers.append(ask())
    end = [re.sub(r".*?(REASON=\S+( REMOTE_REASON=\S+)?).*", r"\1", e, flags=re.S) for _, e in list(c.events)[h0:] if e.startswith("STREAM ") and " CLOSED " in e and field(e, "SOCKS_USERNAME") == "held"]
    row(g, "A connection that was open before the change", "stays on its old circuit and country", f"answers before {answers[:2]}, after each of three changes {answers[2:]}; end of the stream: {end or 'still open'}", None)
    c.cmd("SETCONF ExitNodes={aq} StrictNodes=1")
    time.sleep(6)                            # old circuits are out of the way by then, see I2
    r = exit_country(t, "none1", 20)
    row(g, "A country without exits (Antarctica), asked 6 s after the change", "no connection", f"{r[0]}, {r[2]}, after {r[1]:.0f} s; bootstrap still {c.info('status/bootstrap-phase')}", r[0] is None, True)
    c.cmd("SETCONF StrictNodes=0")
    time.sleep(6)
    r = exit_country(t, "none2", 20)
    row(g, "The same country with StrictNodes=0", "no connection either: StrictNodes does not count for ExitNodes", f"{r[0]}, {r[2]}, after {r[1]:.0f} s", r[0] is None)
    c.cmd("RESETCONF ExitNodes StrictNodes")
    r = exit_country(t, "again1")
    row(g, "RESETCONF ExitNodes StrictNodes", "works again at once", f"{r[0]} after {r[1]:.1f} s", r[0] is not None)
    b = [e for _, e in c.events if "BOOTSTRAP PROGRESS" in e]
    row(g, "Bootstrap during all changes", "stays at 100 %", f"last: {re.search(r'PROGRESS=[0-9]+', b[-1]).group(0) if b else None}", bool(b) and "PROGRESS=100" in b[-1])


MODES = {
    "SETCONF alone": [],
    "the way of 3.13 (SETCONF ExitNodes, SETCONF StrictNodes, NEWNYM)": [],
    "ConfluxEnabled 0 from the start": ["ConfluxEnabled 0"],
    "ConfluxEnabled=0 in the same SETCONF": [],
    "ConfluxEnabled=0 in the same SETCONF, RESETCONF ConfluxEnabled 4 s later": [],
    "SETCONF, and every built circuit with another country is closed at its event": [],
}


def case_exit_race(rounds=14):
    """How often does a request leave in the wrong country right after a change? One Tor per way, many changes."""
    g = "I2. Wrong country right after a change"
    ths = []

    def country_of(c, fp, known):
        if fp not in known:
            m = re.search(r"\nr \S+ \S+ (?:\S+ )?\S+ \S+ (\d+\.\d+\.\d+\.\d+)", "\n" + (c.info("ns/id/" + fp) or ""))
            known[fp] = c.info("ip-to-country/" + m.group(1)) if m else "?"
        return known[fp]

    def one(n, mode, extra):
        t = Tor(f"race-{n}", TORDIRS["main"], new_data_dir(ROOTS["main"], f"data race {n}", True), extra)
        c = t.control()
        if not c:
            row(g, mode, "", f"Tor did not start {t.warnings()}", False)
            return
        t.network_on()
        if not t.wait_done(90):
            row(g, mode, "", "no 100 %", False)
            t.stop()
            return
        want, known, stop, closed = [None], {}, [False], [0]

        def guard():
            """Reads the circuit events and closes what ends in another country."""
            i = 0
            while not stop[0] and not c.closed:
                ev = list(c.events)
                for _, e in ev[i:]:
                    p = e.split()
                    if want[0] and p[0] == "CIRC" and p[2] == "BUILT" and re.search(r"PURPOSE=(GENERAL|CONFLUX_)", e):
                        fps = re.findall(r"\$([0-9A-F]{40})", e)
                        if fps and country_of(c, fps[-1], known) != want[0]:
                            c.cmd("CLOSECIRCUIT " + p[1])
                            closed[0] += 1
                i = len(ev)
                time.sleep(0.005)
        if "event" in mode:
            threading.Thread(target=guard, daemon=True).start()
        right, wrong, none, late, pairs, hows = 0, 0, 0, [], [], {}
        for i in range(rounds):
            cc = ("de", "nl", "us", "fr")[i % 4]
            want[0] = cc
            t0 = time.time()
            if "3.13" in mode:
                c.cmd(f"SETCONF ExitNodes=\"{{{cc}}}\"")
                c.cmd("SETCONF StrictNodes=1")
                c.cmd("SIGNAL NEWNYM")
            else:
                c.cmd(f"SETCONF {'ConfluxEnabled=0 ' if 'same' in mode else ''}ExitNodes={{{cc}}} StrictNodes=1")
            res = []

            def ask(j, wait):
                time.sleep(wait)
                res.append((wait, *exit_country(t, f"r{i}-{j}", 25)))
            asks = [threading.Thread(target=ask, args=(j, w)) for j, w in enumerate((0, 0.5, 1, 2, 3))]
            [x.start() for x in asks]
            [x.join() for x in asks]
            for w, got, _, how in res:
                right += got == cc
                none += got is None
                if got not in (cc, None):
                    wrong += 1
                    late.append(w)
                if got != cc:
                    hows[how] = hows.get(how, 0) + 1
            time.sleep(0.3)
            if "RESETCONF" in mode:
                time.sleep(0.5)
                c.cmd("RESETCONF ConfluxEnabled")
                time.sleep(2.5)              # paired circuits get built again before the next change
                pairs.append(len(re.findall(r"PURPOSE=CONFLUX_LINKED", c.info("circuit-status") or "")))
        stop[0] = True
        save_tor(t)
        t.stop()
        seen = f"{rounds} changes, 5 requests each (0, 0.5, 1, 2 and 3 s after the change): right {right}, wrong {wrong}, no connection {none}; wrong ones came at {sorted(late)} s; circuit kinds or errors of those that were not right: {hows}" + (f"; circuits closed {closed[0]}" if "event" in mode else "") + (f"; paired circuits open before the next change: {pairs}" if pairs else "")
        RACE[mode] = (right, wrong, none)
        bad = mode == "SETCONF alone" or "3.13" in mode
        row(g, mode, "wrong ones happen" if bad else "no wrong country", seen, (wrong > 0) if bad else (wrong == 0 and right > 0), bad)
    for n, (mode, extra) in enumerate(MODES.items()):
        th = threading.Thread(target=one, args=(n, mode, extra))
        th.start()
        ths.append(th)
    for th in ths:
        th.join()


RACE = {}


# ---------------------------------------------------------------- J: the same from .NET
def case_dotnet():
    g = "J. The same from .NET"
    exe = shutil.which("dotnet")
    if not exe:
        row(g, "dotnet", "is on the machine", "missing", None)
        return
    v = subprocess.run([exe, "--version"], capture_output=True, text=True).stdout.strip()
    tfm = "net" + v.split(".")[0] + ".0"
    src = os.path.join(WORK, "dotnet")
    shutil.copytree(os.path.join(HERE, "dotnet"), src, dirs_exist_ok=True)
    r = subprocess.run([exe, "build", "-c", "Release", f"-p:LabFramework={tfm}", "-o", os.path.join(WORK, "starter"), "--nologo", "-v", "q"], cwd=src, capture_output=True, text=True, timeout=240)
    dll = os.path.join(WORK, "starter", "Starter.dll")
    if not os.path.exists(dll):
        row(g, f"Build ({v})", "builds", (r.stdout + r.stderr)[-400:], False)
        return
    d = new_data_dir(ROOTS["umlaut"], "data dotnet Größe", True)
    for bom in (False, True):
        r = subprocess.run([exe, dll, os.path.join(TORDIRS["umlaut"], "tor" + EXE), d, "bom" if bom else "plain"], capture_output=True, timeout=150)
        text = r.stdout.decode("utf-8", "replace")
        save_log(f"dotnet-{'bom' if bom else 'plain'}", text.splitlines())
        last = [l for l in text.splitlines() if l.startswith("RESULT")]
        if bom:
            row(g, "Counter test: StreamWriter with Encoding.UTF8 (writes a byte order mark)", "Tor refuses", last[0] if last else text[-200:], "100" not in (last[0] if last else ""), True)
        else:
            row(g, f"ProcessStartInfo with redirected input, {tfm}, folder with a blank and ö, ß", "100 %, login with the password, TAKEOWNERSHIP, gone after the program ends", last[0] if last else text[-300:], bool(last) and "bootstrap=100" in last[0] and "login=250" in last[0])


# ---------------------------------------------------------------- K: Conjure
def case_conjure(raw):
    g = "K. Conjure"
    cdir = os.path.join(WORK, "conjure")
    shutil.copytree(os.path.join(raw, "tor"), os.path.join(cdir, "tor"), dirs_exist_ok=True)
    td = os.path.join(cdir, "tor")
    for n in ("geoip", "geoip6"):
        shutil.copy2(os.path.join(raw, "data", n), td)
    client = PT + "conjure-client" + EXE
    row(g, "Program in Tor's own bundle " + BUNDLE, "there", f"{os.path.exists(os.path.join(td, client))}", os.path.exists(os.path.join(td, client)))
    f = os.path.join(td, client)
    fact(f"conjure-client is {os.path.getsize(f) / 1e6:.1f} MB, lyrebird {os.path.getsize(os.path.join(td, LYREBIRD)) / 1e6:.1f} MB.")
    # who are we, seen from outside
    ips = []
    for u in ("https://check.torproject.org/api/ip", "https://api.ipify.org", "https://ifconfig.me/ip", "https://checkip.amazonaws.com") * 2:
        x = quiet(lambda: fetch(u, 1).decode())
        m = re.search(r"\d+\.\d+\.\d+\.\d+", x or "")
        if m:
            ips.append(m.group(0))
    fact(f"Conjure needs one stable outside address: {len(ips)} questions to four services saw {len(set(ips))} address(es) of this runner.")
    for name, host in (("registration.refraction.network", "registration.refraction.network"), ("amp.refraction.network", "amp.refraction.network")):
        x = quiet(lambda: len({a[4][0] for a in socket.getaddrinfo(host, 443)}))
        y = quiet(lambda: https_get(host, "/", timeout=15)[0]) if isinstance(x, int) else "-"
        row(g, f"Station's registration server: {name}", "answers", f"addresses {x}, HTTPS / answers {y}", None)
    x = quiet(lambda: https_get("registration.refraction.network", "/api/register-bidirectional", timeout=15)[0])
    row(g, "GET /api/register-bidirectional", "any HTTP answer shows a running program", f"{x}", None)

    torrc = fetch(CONJURE_TORRC).decode()
    line = re.search(r"^Bridge (conjure .*)$", torrc, re.M).group(1).strip()
    SECRETS.add_bridge(line)
    fp = re.search(r" ([0-9A-F]{40})\b", line).group(1)
    addr = line.split()[1]
    url, fronts = re.search(r"url=(\S+)", line).group(1), re.search(r"fronts=(\S+)", line).group(1)
    row(g, "The CDN fronts of Tor's current line", "answer", f"HTTP {[quiet(lambda f=f: front_status(url, [f])[0]) for f in fronts.split(',')]}", None)
    def bridge_direct():
        h, p = addr.rsplit(":", 1)
        with socket.create_connection((h.strip("[]"), int(p)), 10) as s:
            ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
            ctx.check_hostname, ctx.verify_mode = False, ssl.CERT_NONE
            with ctx.wrap_socket(s) as t:
                return "open, speaks " + str(t.version())
    row(g, "The bridge behind Tor's current line, asked directly at the address in the line (the station would connect there)", "open", str(quiet(bridge_direct)), None)
    nofp = f"conjure {addr}"
    old = re.search(r'"(conjure 192[^"]*)"', fetch(OLD_LINES).decode("utf-8-sig")).group(1)
    direct = "https://registration.refraction.network"      # the client puts /api/register-bidirectional behind it
    tries = {
        "1. The line and plugin line of 3.13": (old, f" -registerURL {direct}/api"),
        "2. Tor's current line (client/torrc in Tor's repository)": (line, ""),
        "3. Tor's current line without the fingerprint": (line.replace(" " + fp, ""), ""),
        "4. Without fingerprint, transport min": (f"{nofp} url={url} fronts={fronts} transport=min", ""),
        "5. Without fingerprint, transport dtls (UDP)": (f"{nofp} url={url} fronts={fronts} transport=dtls", ""),
        "6. Without fingerprint, registration straight at the station, min": (f"{nofp} url={direct} transport=min", ""),
        "7. Without fingerprint, registration straight at the station, prefix": (f"{nofp} url={direct} transport=prefix", ""),
        "8. Without fingerprint, registration by DNS, min": (f"{nofp} registrar=dns url=https://registration.refraction.network transport=min", ""),
        "9. Without fingerprint, registration through the AMP cache, prefix": (f"{nofp} url=https://amp.refraction.network registrar=ampcache ampcache=https://cdn.ampproject.org/ fronts=www.google.com transport=prefix", ""),
    }

    def run(name, bridge, args):
        for i in (1, 2):
            try:
                n = name.split(".")[0]
                d = new_data_dir(cdir, f"data{n}-{i}", True)
                logfile = os.path.join(cdir, f"client-{n}-{i}.log")
                t = Tor(f"conjure-{n}-{i}", td, d, [f"ClientTransportPlugin conjure exec {client}{args} -log {logfile} -unsafe-logging", *bridge_conf([bridge])])
                if not t.control():
                    row(g, f"{name}, round {i}", "100 %", f"Tor did not start {t.warnings()}", False)
                    return
                t.network_on()
                done = t.wait_done(200)
                ok = is_tor(t.socks_port())[0] if done else None
                text = open(logfile, encoding="utf-8", errors="replace").read() if os.path.exists(logfile) else ""
                stages = {k: len(re.findall(p, text)) for k, p in {
                    "registration errors": r"Error registering with station", "registration accepted, dial begins": r"Attempting to Connect using", "connected to a phantom": r"Connected to phantom \S+ using",
                    "phantom dials failed": r"failed to dial phantom", "refused": r"connection refused", "timeouts": r"i/o timeout|deadline exceeded|timed out"}.items()}
                mism = [l[l.index("["):] for _, l in t.log if "fingerprint" in l.lower() or "identity" in l.lower() or "TLS_ERROR" in l or "Problem bootstrapping" in l][:2]
                row(g, f"{name}, round {i}", "100 %", f"{'100 % after ' + str(round(done)) + ' s, IsTor ' + str(ok) if done else str(t.progress()) + ' % after 200 s'}; {stages}; {mism}", None)
                for ip, port in sorted(set(re.findall(r"Connected to phantom (\d+\.\d+\.\d+\.\d+):(\d+)", text)))[:3]:
                    # was that the station, or simply a computer that lives at this address?
                    def plain():
                        with socket.create_connection((ip, int(port)), 8) as s:
                            s.settimeout(8)
                            s.sendall(os.urandom(64))
                            try:
                                x = s.recv(12)
                            except OSError as e:
                                return f"takes the connection, then {type(e).__name__}"
                            return "takes the connection and answers " + repr(re.sub(rb"[^ -~]", b".", x))
                    row(g, f"{name}, round {i}: a phantom address that took a connection, tried again without any registration", "a station stays silent, a living computer answers", f"port {port}: {quiet(plain)} (if this only says 'timed out', no connection came about)", None)
                kinds = {}
                for l in text.splitlines():
                    s = re.sub(r"^\S+ \S+ |\[[^\]]*\] ?", "", SECRETS.scrub(l))
                    s = re.sub(r"[0-9a-f]{8,}|\d+", "N", s)[:200]
                    kinds[s] = kinds.get(s, 0) + 1
                save_log(f"conjure-{n}-{i}-client", [f"{v:4d} x {k}" for k, v in sorted(kinds.items(), key=lambda x: -x[1])[:60]])
                save_tor(t)
                if done:
                    desc = t.find(r"new bridge descriptor '([^']*)'")
                    CONJURE.append((name, desc.group(1) if desc else "?", hashlib.sha1(bytes.fromhex(m.group(1))).hexdigest().upper() if (m := t.find(r"descriptor.*\$([0-9A-F]{40})")) else "?"))
                t.stop()
                if done or time.time() - START > LIMIT - 330:
                    return
            except Exception as e:  # noqa: BLE001
                row(g, f"{name}, round {i}", "", f"script error {type(e).__name__}: {e}", False)
                return
    ths = [threading.Thread(target=run, args=(n, *v)) for n, v in tries.items()]
    for th in ths:
        th.start()
        time.sleep(1.5)
    for th in ths:
        th.join()
    best = [n for n, _, _ in CONJURE]
    row(g, "Summary", "at least one way reaches 100 %", f"{len(best)} of {len(tries)} ways reached 100 %: {best}", bool(best))
    for n, nick, hfp in CONJURE:
        same = hfp == hashlib.sha1(bytes.fromhex(fp)).hexdigest().upper()
        fact(f"Conjure way {n.split('.')[0]}: the bridge has the identity of Tor's published line: {same}; it is the bridge that Tor's statistics list as the running Conjure bridge: {hfp == '8B5EA1CE6948F2A002F4B6103CC9FDD6617D5E8E'}")


CONJURE = []


def front_status(url, fronts):
    host = re.search(r"//([^/]+)", url).group(1)
    out = []
    for f in fronts:
        s = socket.create_connection((f, 443), 15)
        with ssl.create_default_context().wrap_socket(s, server_hostname=f) as t:
            t.sendall(f"GET / HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n".encode())
            out.append(t.recv(200).split(b" ")[1].decode())
    return out


# ---------------------------------------------------------------- main
BRIDGES, ROOTS, TORDIRS, NOBLANK, USED, LEAKS = {}, {}, {}, {}, [], []


def guarded(f, *a):
    def run():
        try:
            f(*a)
        except Exception as e:  # noqa: BLE001
            import traceback
            save_log("error-" + f.__name__, traceback.format_exc().splitlines())
            row("Z. Script", f.__name__, "no error", f"{type(e).__name__}: {e}", False)
    th = threading.Thread(target=run, daemon=True, name=f.__name__)
    th.start()
    return th


def seed():
    d = new_data_dir(ROOTS["plain"], "data-seed", False)
    t = Tor("seed", TORDIRS["plain"], d, [], start=False)
    t.args = t.args[:3]
    t.start()
    if t.control():
        t.network_on()
        done = t.wait_done(120)
        row("A. Configuration through standard input", "Direct Tor, the whole command line is 'tor -f -'", "100 %", f"{done and round(done)} s", bool(done))
        time.sleep(3)
        t.ctl.cmd("SIGNAL SHUTDOWN")
        t.watch.wait_gone(20)
        SEED["dir"] = d
    save_tor(t)
    SEED_READY.set()


def main():
    os.makedirs(LOGS, exist_ok=True)
    raw = get_bundle()
    BRIDGES.update(load_bridges())
    say("bridges loaded: " + str({k: len(v) for k, v in BRIDGES.items()}))
    folders = {"plain": "plain", "blank": "Onion Hop", "umlaut": "Zwiebel Größe", "other": "Лук 洋葱", "main": "Onion Hop Größe" if WIN else "Onion Hop Größe Лук"}
    for k, n in folders.items():
        ROOTS[k] = os.path.join(WORK, n)
        TORDIRS[k] = make_tor_dir(raw, ROOTS[k])
    for k, n in (("umlaut", "Größe"), ("other", "Лук")):
        NOBLANK[k] = make_tor_dir(raw, os.path.join(WORK, n))
    exe = os.path.join(TORDIRS["plain"], "tor" + EXE)
    env = dict(os.environ) if WIN else dict(os.environ, LD_LIBRARY_PATH=TORDIRS["plain"])
    v = subprocess.run([exe, "--version"], capture_output=True, env=env).stdout.decode("utf-8", "replace").splitlines()[0]
    lv = subprocess.run([os.path.join(TORDIRS["plain"], LYREBIRD), "-version"], capture_output=True).stdout.decode().strip()
    fact(f"{v}; {lv}; only lyrebird lies in pluggable_transports, no webtunnel-client.")
    write_result()
    cl = CommandLines()
    cl.start()
    planted = []
    first = [guarded(seed), guarded(case_process_list, planted)]
    time.sleep(6)
    work = [guarded(case_transport, "obfs4", 3, 100), guarded(case_transport, "webtunnel", 3, 100),
            guarded(case_transport, "snowflake", 3, 150, 6), guarded(case_transport, "meek_lite", 3, 180, 1), guarded(case_conjure, raw)]
    quick = [guarded(case_stdin), guarded(case_reload), guarded(case_control)]
    for th in first:
        th.join(200)
    work += [guarded(case_streams), guarded(case_owner), guarded(case_multi)]
    for th in quick:
        th.join(200)
    more = [guarded(case_data_dirs), guarded(case_dotnet)]
    for th in more + work[-3:]:              # not everything at once: 25 Tors that read GeoIP files block a small computer
        th.join(300)
    more.append(guarded(case_paths))
    more[-1].join(300)
    work += more + [guarded(case_exit_race)]
    for th in work + quick:
        th.join(max(1, LIMIT - (time.time() - START)))
    late = [th.name for th in work + quick + first if th.is_alive()]
    if late:
        row("Z. Script", "time limit", "everything done", f"still running: {late}", False)
    # the process list, looked at in the end
    g = "A. Configuration through standard input"
    cl.stop_now = True
    needles = sorted({x for b in USED for x in bridge_needles(b)})
    secrets = [t.password for t in ALL] + [t.hash for t in ALL]
    a, b, c = cl.hits(needles), cl.hits(secrets), cl.hits(planted) if planted else []
    tors = [l for l in cl.seen if re.search(r"[\\/]tor(\.exe)?\"? +-f +-( |$)", l)]
    row(g, "Process list of all users during the whole run: bridge data", "never seen", f"{cl.rounds} looks, {len(cl.seen)} different command lines, {len(tors)} of them our Tor; {len(needles)} secrets of {len(USED)} bridge lines searched, found in {len(a)}", not a and cl.rounds > 20 and bool(tors))
    row(g, "Process list: control passwords and their hashes", "never seen", f"{len(secrets)} searched, found in {len(b)}", not b and bool(tors))
    row(g, "Counter test: one Tor started the way of 3.13 (bridge as argument)", "the same search finds it", f"found in {len(c)} command lines", bool(c), True)
    save_log("command-lines-of-tor", sorted({l for l in cl.seen if re.search(r"tor|lyrebird|conjure", l, re.I)})[:80])
    slow = sorted((t.login_time for t in ALL if t.login_time is not None), reverse=True)
    fact(f"The control port is open before Tor answers there: {len(slow)} logins, the slowest answers took {[round(x, 1) for x in slow[:3]]} s, the middle one {round(slow[len(slow) // 2], 1)} s (up to 20 Tors at the same time on this machine).")
    for kind, env_hit, files, logs in LEAKS:
        fact(f"{kind}: bridge data in the environment of Tor or lyrebird: {'not looked at' if env_hit is None else env_hit}; files in the DataDirectory with bridge data after use: {files}; lines of Tor's notice log with bridge data: {logs}")
    for t in ALL:
        if t.proc and t.proc.poll() is None:
            t.proc.kill()
    time.sleep(1)
    write_result(True)
    # nothing of a bridge may be in what gets uploaded
    allneedles = {x for k in BRIDGES for b in BRIDGES[k] for x in bridge_needles(b)}
    hits, total = 0, 0
    for r, _, fs in os.walk(OUT):
        for n in fs:
            total += 1
            with open(os.path.join(r, n), encoding="utf-8", errors="replace") as f:
                x = f.read()
            if any(w in x for w in allneedles):
                hits += 1
                os.remove(os.path.join(r, n))
    probe = "x " + next(iter(allneedles)) + " y"
    row("Z. Script", "Bridge data in the uploaded files", "none", f"{hits} of {total} files (removed if any); the same search finds a planted one: {any(w in probe for w in allneedles)}", hits == 0)
    write_result(True)
    os._exit(0)


if __name__ == "__main__":
    try:
        main()
    except Exception as e:  # noqa: BLE001
        import traceback
        os.makedirs(LOGS, exist_ok=True)
        save_log("error-main", traceback.format_exc().splitlines())
        row("Z. Script", "main", "no error", f"{type(e).__name__}: {e}", False)
        os._exit(0)
