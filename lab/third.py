"""Second look at E5 on Linux, second run. GitHub's machine only.

'Only some apps' with the shared plan and sockets that are tied to an address of the computer: sing-box sends only those packets into
its tunnel whose socket has no address yet. A browser in a video call ties its sockets, and so do some file sharing programs.
Then the same with two more things that the helper could do. And a kernel WireGuard connection that starts after the tunnel."""
import json
import os
import re
import statistics
import subprocess
import sys
import threading
import time
import traceback
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit(0)
sys.path.insert(0, str(Path(__file__).parent))
import rtc  # noqa: E402

FOUND = "/tmp/e5/rtc.jsonl"
if __name__ == "__main__" and sys.argv[1:2] == ["page"]:
    rtc.serve(9300, FOUND)

import linux  # noqa: E402
import second  # noqa: E402
from linux import LAB, OUT, WORK, end, install, must, ns, run, say, sudo  # noqa: E402
from second import SECTIONS, SERVER, as_me, table, wire, write_result  # noqa: E402

OWN4, OWN6, MARK, CATCH = "10.99.0.2", "fd00:99::2", 0x2333, 0x2334
# What the helper would add. New connections that did not come from sing-box and would leave past the tunnel get a mark, and the mark leads
# them into the tunnel, where the path decides. Answers of a server on this computer keep their way.
CATCH_RULES = f"""table inet onionhop_catch {{
  chain out {{
    type route hook output priority mangle; policy accept;
    meta mark {MARK} return
    oifname {{ "lo", "OnionHop" }} return
    ct direction reply return
    fib daddr type {{ local, broadcast, multicast }} return
    ip daddr {{ 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 169.254.0.0/16 }} return
    ip6 daddr {{ fc00::/7, fe80::/10 }} return
    meta nfproto {{ ipv4, ipv6 }} meta l4proto {{ tcp, udp }} counter meta mark set {CATCH}
  }}
}}
"""


def bound():
    chosen, other = install("Chosen App", "Chosen"), install("Other App", "Other")
    must("sudo", "cp", "-L", "/usr/bin/curl", chosen.parent / "curl")
    sudo("ip", "-6", "addr", "add", "fd00:99::1/64", "dev", "lab0", "nodad")
    must(*ns("lab", "ip", "-6", "addr", "add", "fd00:99::2/64", "dev", "lab1", "nodad"))
    must(*ns("lab", "ip", "-6", "route", "add", "default", "via", "fd00:99::1"))
    sudo("ip", "route", "add", "local", "203.0.113.0/24", "dev", "lo")
    sudo("ip", "-6", "route", "add", "local", "2001:db8:5::/48", "dev", "lo")
    sudo("ip", "-6", "addr", "add", second.SERVER6 + "/128", "dev", "lo", "nodad")
    sudo("apt-get", "install", "-y", "--no-install-recommends", "wireguard-tools", limit=200)
    say("rp_filter:", run(*ns("lab", "sysctl", "net.ipv4.conf.all.rp_filter", "net.ipv4.conf.default.rp_filter", "net.ipv4.conf.lab1.rp_filter"))[1].replace("\n", " "))
    as_root = ["sudo", "env", "ONIONHOP_DISPOSABLE_MACHINE=1", sys.executable]
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    helpers = [subprocess.Popen([*as_root, str(LAB / "second.py"), "sniff", "lab0", str(second.WIRE)]), subprocess.Popen([*as_root, str(LAB / "second.py"), "answers"]),
               subprocess.Popen(ns("lab", "sudo", "-u", linux.ME, "env", "ONIONHOP_DISPOSABLE_MACHINE=1", sys.executable, str(LAB / "third.py"), "page")),
               subprocess.Popen(ns("lab", "sudo", "-u", linux.ME, sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(OUT / "socks-third.jsonl")), **quiet),
               subprocess.Popen(ns("lab", "sudo", "-u", linux.ME, sys.executable, "-m", "http.server", "8088", "--bind", "0.0.0.0", "--directory", "/var/empty" if Path("/var/empty").exists() else "/usr/share/doc/bash"), **quiet)]
    time.sleep(2)
    rows, ready = [], second.guard_up()
    fox = next((p for p in ("/usr/lib/firefox/firefox", "/opt/firefox/firefox") if Path(p).exists()), "/usr/lib/firefox/firefox")
    keys = WORK / "wg"

    def client():
        """A new WireGuard interface, so that the kernel has not chosen a source address yet."""
        run(*ns("lab", "ip", "link", "del", "labwg0"))
        for command in (["ip", "link", "add", "labwg0", "type", "wireguard"],
                        ["wg", "set", "labwg0", "private-key", str(keys / "client"), "peer", (keys / "server.pub").read_text(), "endpoint", f"{second.PEER}:51820", "allowed-ips", "10.77.0.0/24", "persistent-keepalive", "1"],
                        ["ip", "addr", "add", "10.77.0.2/24", "dev", "labwg0"], ["ip", "link", "set", "labwg0", "up"]):
            run(*ns("lab", *command))

    def guard(title, wanted):
        began = time.time()
        time.sleep(1)
        text = run(*ns("lab", "ping", "-c", "16", "-i", "0.5", "-W", "1", "10.77.0.1"), limit=40)[1]
        found = re.search(r"(\d+) received", text)
        got = int(found[1]) if found else 0
        seen = sum(stamp >= began for stamp in wire()["wireguard"])
        rows.append((title, {True: "works", False: "refused", None: "written down"}[wanted], f"{got} of 16 pings answered, {seen} WireGuard packets outside", None if wanted is None else (got > 8) == wanted))

    def logins(host):
        path = OUT / "socks-third.jsonl"
        entries = [json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []
        return sorted({entry["login"] for entry in entries if entry["host"] == host})

    def browser(name, case, address, perm):
        """The page reports after 8 seconds. No option --timeout: with it Chrome ends before that (run 2 of the second look)."""
        profile = f"/tmp/e5/profile-{case}"
        page = f"http://127.0.0.1:9300/rtc?perm={perm}&stun={address}:3478&case={case}"
        if name == "Chrome":
            command = ["google-chrome-stable", "--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir={profile}", "--use-fake-ui-for-media-stream", "--use-fake-device-for-media-stream", page]
        else:
            run("sudo", "-u", linux.ME, "mkdir", "-p", profile)
            Path(profile, "user.js").write_text(rtc.FIREFOX)
            command = [fox, "--headless", "--no-remote", "--profile", profile, page]
        job = subprocess.Popen([str(c) for c in linux.as_user("lab", *command)], stdin=subprocess.DEVNULL, **quiet)
        until = time.time() + 30
        while time.time() < until and "did not report" in rtc.result(FOUND, case, OWN4):
            time.sleep(0.5)
        sudo("pkill", "-f", profile)
        end(job)
        return rtc.result(FOUND, case, OWN4)

    def count(program, key, *arguments):
        said = run(*as_me(program, *arguments), limit=60)[1].replace("\n", " ")[:60]
        return wire()["counts"].get(key, 0), said

    def round_(name, last, wanted):
        """'last' keeps the addresses of the two rounds apart. 'wanted': what must be outside for the chosen programs (None: written down)."""
        note = f"{name}: "

        def judge(title, seen, said, target, expect, extra=""):
            rows.append((note + title, "written down" if expect is None else "something outside" if expect else "0 outside", f"**{seen}** outside, it said: {said}{extra}", None if expect is None else bool(seen) == expect))
        seen, said = count(chosen, f"u4{last}", "-bound", OWN4, f"203.0.113.{last + 1}", "7002", "50", f"u4{last}")
        judge("chosen program, 50 UDP sockets tied to the computer's address", seen, said, None, wanted)
        seen, said = count(chosen, f"u6{last}", "-bound", OWN6, f"2001:db8:5::{last + 1}", "7002", "50", f"u6{last}")
        judge("the same over IPv6", seen, said, None, wanted)
        for title, own, host in (("5 TCP connections tied to the computer's address", OWN4, f"203.0.113.{last + 2}"), ("the same over IPv6", OWN6, f"2001:db8:5::{last + 2}")):
            seen, said = count(chosen, "tcp " + host, "-boundtcp", own, host, "8001", "5")
            judge("chosen program, " + title, seen, said, None, wanted, f", at Tor's port with login: {logins(host) or 'no'}")
        host = f"203.0.113.{last + 3}"
        said = run(*as_me(chosen.parent / "curl", "-s", "-m", "3", "-o", "/dev/null", "-w", "%{http_code}", "--interface", "if!lab1", f"http://{host}:8001/"), limit=20)[1]
        judge("chosen program (curl), TCP tied to the network card itself", wire()["counts"].get("tcp " + host, 0), said[-60:], None, None, f", at Tor's port with login: {logins(host) or 'no'}")
        for k, (name, title, perm) in enumerate((n, *t) for n in ("Chrome", "Firefox") for t in (("no microphone allowed", "0"), ("microphone allowed, as in a video call", "1"))):
            address = f"203.0.113.{last - 10 + k}"
            text = browser(name, f"r{last}k{k}", address, perm)
            judge(f"{name} as chosen program, page with WebRTC, {title}", wire()["counts"].get("stun " + address, 0), text, None, None if wanted is None else False)
        seen, said = count(other, f"o4{last}", "-bound", OWN4, f"203.0.113.{last + 4}", "7002", "50", f"o4{last}")
        judge("COUNTER TEST: another program, 50 UDP sockets tied to the address", seen, said, None, True)
        seen, said = count(other, f"o6{last}", "-udpports", "udp6", f"2001:db8:5::{last + 4}", "7002", str(30000 + 100 * last), "50", "300", f"o6{last}")
        judge("COUNTER TEST: another program over IPv6, 50 free UDP sockets", seen, said, None, True)
        said = run(*as_me(other, "-boundtcp", OWN4, SERVER, "8080", "5"), limit=30)[1][:20].replace("\n", " ")
        rows.append((note + "another program, 5 TCP connections tied to the address, to a server outside that answers", "5 connected", said, "connected 5" in said))
        code, text = run("curl", "-s", "-m", "4", "-o", "/dev/null", "-w", "%{http_code}", "--interface", SERVER, f"http://{OWN4}:8088/")
        rows.append((note + "a server on this computer is asked from a foreign address outside", "answers", f"HTTP {text}", text == "200"))

    web = subprocess.Popen([sys.executable, "-m", "http.server", "8080", "--bind", SERVER, "--directory", "/usr/share/doc/bash"], **quiet)
    try:
        apps = [{"regex": f"^{re.escape(str(chosen.parent))}/", "path": "tor", "login": "chosen"}, {"regex": "^/opt/google/chrome/", "path": "tor", "login": "chrome"},
                {"regex": f"^{re.escape(os.path.dirname(fox))}/", "path": "tor", "login": "firefox"}]
        log = "/tmp/e5/second.log"

        def up(config, name):
            Path(log).unlink(missing_ok=True)
            linux.start_tunnel(config, log, "third-" + name)
            time.sleep(1)
        up(second.plan(chosen, apps=apps, mark=MARK), "plan")
        if ready:
            client()
            guard("The plan: kernel WireGuard that starts while the tunnel is up", None)
        round_("The plan", 110, None)
        linux.stop_tunnel()
        time.sleep(1)
        # --- with the two additions
        config = second.plan(chosen, apps=apps, mark=MARK)
        kernel = {"type": "logical", "mode": "and", "rules": [{"network": ["udp"], "user_id": [0]}, {"process_path_regex": ["."], "invert": True}], "action": "route", "outbound": "direct"}
        config["route"]["rules"].insert(-1, kernel)
        if ready:
            up(config, "plan-and-kernel-rule")
            client()
            guard("Only the rule for user 0: kernel WireGuard that starts while the tunnel is up", True)
            linux.stop_tunnel()
            guard("The same WireGuard after the tunnel has ended", True)
        (WORK / "catch.nft").write_text(CATCH_RULES)
        (OUT / "catch.nft").write_text(CATCH_RULES)
        up(config, "plan-and-catch")
        must(*ns("lab", "nft", "-f", str(WORK / "catch.nft")))
        for family in ("-4", "-6"):
            must(*ns("lab", "ip", family, "rule", "add", "pref", "8990", "fwmark", str(CATCH), "lookup", "2022"))
        if ready:
            client()
            guard("With the additions: kernel WireGuard that starts while the tunnel is up", True)
        round_("With the additions", 130, False)
        if ready:
            guard("With the additions: the same WireGuard a minute later", True)
        for title, label, start in (("chosen program, 50 sockets closed at once", "z1", 40000), ("the same, started by root", "z2", 41000)):
            command = [chosen, "-udpports", "udp4", "203.0.113.139", "7002", str(start), "50", "0", label]
            said = run(*(as_me(*command) if label == "z1" else ns("lab", *map(str, command))), limit=60)[1][-60:]
            seen = wire()["counts"].get(label, 0)
            rows.append(("With the additions: " + title, "0 outside", f"**{seen}** outside, it said: {said}", seen == 0))
        say(run(*ns("lab", "nft", "list", "table", "inet", "onionhop_catch"))[1])
        text = sudo("cat", log, limit=60)[1]
        (OUT / "rules-third.txt").write_text("\n".join(f"{n:6d} {line}" for line, n in sorted(second.tally(text).items(), key=lambda pair: -pair[1])[:60]))
        linux.stop_tunnel()
    finally:
        for helper in [*helpers, web]:
            end(helper)
        table("Sockets tied to an address, 'only some apps', counted outside", rows)


def pairs():
    """What does ConfluxEnabled 0 cost? Every Tor picks its own guard, so one pair of Tors says little. Twelve pairs."""
    import shutil
    folder = WORK / "second-tor"
    shutil.copytree(WORK / "tor/tor", folder)
    for name in ("geoip", "geoip6"):
        shutil.copy2(WORK / "tor/data" / name, folder)
    results = [{"on": [], "off": []} for _ in range(12)]
    with ThreadPoolExecutor(4) as pool:
        list(pool.map(lambda pair: speed(folder, *pair), enumerate(results)))
    rows, middle = [], {"on": [], "off": []}
    for number, out in enumerate(results):
        text = []
        for way in ("on", "off"):
            rates = [size / 1e6 / total for size, total in out[way] if size >= 2_000_000]
            if rates:
                middle[way].append(statistics.median(rates))
            text.append(f"{way}: {', '.join(f'{r:.2f}' for r in rates)} ({len(rates)} of {len(out[way])} complete)")
        rows.append((f"Pair {number + 1}: 2 MB four times, MB per second with the time until the first byte", "written down", "; ".join(text) + " " + out.get("error", ""), None))
    rows.append(("Middle of each Tor", "written down", "; ".join(f"Conflux {way}: {', '.join(f'{v:.2f}' for v in values)}, middle of all {statistics.median(values):.2f}" for way, values in middle.items() if values), None))
    table("What `ConfluxEnabled 0` costs, twelve pairs of Tors", rows)
    (OUT / "third-speed.json").write_text(json.dumps(results, indent=1))


def speed(folder, number, out):
    import ssl
    import e4lab
    host, path = "dist.torproject.org", "/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz"
    try:
        tors = {"on": second.start(f"on{number}", [], folder), "off": second.start(f"off{number}", ["ConfluxEnabled 0"], folder)}
        time.sleep(12)
        for i in range(4):
            for way in (("on", "off") if (i + number) % 2 else ("off", "on")):
                began = time.time()
                try:
                    raw = e4lab.socks_open(tors[way].socks, host, 443, f"speed{i}", "x", 40)
                    with ssl.create_default_context().wrap_socket(raw, server_hostname=host) as conn:
                        conn.sendall(f"GET {path} HTTP/1.1\r\nHost: {host}\r\nRange: bytes=0-1999999\r\nConnection: close\r\n\r\n".encode())
                        size = 0
                        while time.time() - began < 45:
                            part = conn.recv(65536)
                            if not part:
                                break
                            size += len(part)
                    out[way].append((size, round(time.time() - began, 2)))
                except (OSError, e4lab.SocksError):
                    out[way].append((0, 0))
        [tor.stop() for tor in tors.values()]
    except Exception as error:
        traceback.print_exc()
        out["error"] = f"{type(error).__name__}: {error}"[:200]


def main():
    WORK.mkdir(mode=0o755)
    sudo("sysctl", "-qw", "kernel.apparmor_restrict_unprivileged_userns=0")
    threads, failed = linux.in_parallel(tor=linux.get_tor, singbox=linux.get_singbox, program=linux.build_program)
    linux.make_networks()
    for name in threads:
        threads[name].join(330)
    if failed:
        SECTIONS.append("Preparation failed: " + json.dumps(failed))
    write_result()

    def guarded(name, job):
        try:
            job()
        except Exception:
            traceback.print_exc()
            SECTIONS.append(f"{name} stopped: " + traceback.format_exc()[-800:])
            write_result()
    other = threading.Thread(target=guarded, args=("The speed", pairs), daemon=True)
    other.start()
    guarded("The tied sockets", bound)
    linux.stop_tunnel()
    other.join(700)
    write_result()
    say("all done")
    os._exit(0)


if __name__ == "__main__":
    main()
