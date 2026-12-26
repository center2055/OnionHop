"""Experiment E5 on Linux: which program does sing-box see, and an own way per program. Runs on GitHub's machine only."""
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
import traceback
from pathlib import Path

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit(0)
sys.path.insert(0, str(Path(__file__).parent))
import common  # noqa: E402

LAB, OUT, WORK = Path(__file__).parent.resolve(), Path("out").resolve(), Path("/tmp/e5")
APPS = Path("/opt/Lab Programs")
ME, UID = os.environ.get("USER") or "runner", os.getuid()
SESSION = {"HOME": str(Path.home()), "PATH": os.environ["PATH"] + ":/snap/bin", "XDG_RUNTIME_DIR": f"/run/user/{UID}",
           "DBUS_SESSION_BUS_ADDRESS": f"unix:path=/run/user/{UID}/bus", "LANG": "C.UTF-8", "USER": ME}
BUNDLE = "tor-expert-bundle-linux-x86_64-16.0.4.tar.gz"
SING = "sing-box-1.14.9-linux-amd64.tar.gz"
SING_SHA = "24cadd90f6907ea0c5786a7dd61a3bfc1aa6b6fd0c4455fcf8737b57f6018f33"
RUNTIME = "https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64"
RUNTIME_SHA = "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d"
SECTIONS, START = [], time.time()


def say(*words):
    print(f"{time.time() - START:6.1f}", *words, flush=True)


def run(*command, limit=120, **options):
    try:
        done = subprocess.run([str(c) for c in command], capture_output=True, text=True, errors="replace", timeout=limit, check=False, **options)
        return done.returncode, (done.stdout + done.stderr).strip()
    except subprocess.TimeoutExpired:
        return -1, "timeout"


def must(*command, **options):
    code, text = run(*command, **options)
    if code:
        raise RuntimeError(f"{' '.join(map(str, command))[:160]} -> {code}: {text[-400:]}")
    return text


def sudo(*command, **options):
    return run("sudo", *command, **options)


def fetch(url, target, sha=None):
    must("curl", "-fsSL", "--retry", "4", "--retry-all-errors", "--connect-timeout", "20", "-o", target, url, limit=240)
    if sha:
        found = must("sha256sum", target).split()[0]
        if found != sha:
            raise RuntimeError(f"wrong SHA-256 of {target}")
    return target


# ------------------------------------------------------------------ preparation, each part in its own thread

def get_tor():
    folder = WORK / "tor"
    folder.mkdir()
    base = "https://dist.torproject.org/torbrowser/16.0.4/"
    try:
        sums = fetch(base + "sha256sums-signed-build.txt", folder / "sums.txt")
        fetch(base + BUNDLE, folder / BUNDLE)
    except RuntimeError:
        base = "https://archive.torproject.org/tor-package-archive/torbrowser/16.0.4/"
        sums = fetch(base + "sha256sums-signed-build.txt", folder / "sums.txt")
        fetch(base + BUNDLE, folder / BUNDLE)
    wanted = next(line.split()[0] for line in sums.read_text().splitlines() if line.endswith(BUNDLE))
    if must("sha256sum", folder / BUNDLE).split()[0] != wanted:
        raise RuntimeError("wrong SHA-256 of the Tor bundle")
    must("tar", "-xzf", folder / BUNDLE, "-C", folder)


def get_singbox():
    fetch(f"https://github.com/SagerNet/sing-box/releases/download/v1.14.9/{SING}", WORK / SING, SING_SHA)
    must("tar", "-xzf", WORK / SING, "-C", WORK, "--strip-components=1")


def build_program():
    go = shutil.which("go") or next(iter(sorted(Path("/opt/hostedtoolcache/go").glob("*/x64/bin/go"))), None)
    must(go, "build", "-trimpath", "-o", WORK / "labprog", ".", cwd=LAB / "prog", env={**os.environ, "CGO_ENABLED": "0"}, limit=240)


def get_snap():
    say("snap:", *sudo("snap", "install", "firefox", limit=400))


def get_flatpak():
    sudo("apt-get", "update", limit=120)
    say("apt:", sudo("apt-get", "install", "-y", "--no-install-recommends", "flatpak", "fuse3", "squashfs-tools", "dbus-user-session", limit=300)[1][-200:])
    READY["apt"].set()
    say("remote:", sudo("flatpak", "remote-add", "--if-not-exists", "flathub", "https://dl.flathub.org/repo/flathub.flatpakrepo", limit=60))
    say("flatpak:", sudo("flatpak", "install", "-y", "--noninteractive", "--no-related", "flathub", "org.mozilla.firefox", limit=500)[1][-300:])


READY = {"apt": threading.Event()}


def build_appimage():
    READY["apt"].wait(330)
    folder = WORK / "AppDir"
    (folder / "usr/bin").mkdir(parents=True)
    shutil.copy(WORK / "labprog", folder / "usr/bin/lab-image-program")
    (folder / "AppRun").write_text('#!/bin/sh\nexec "$APPDIR/usr/bin/lab-image-program" "$@"\n')
    (folder / "AppRun").chmod(0o755)
    fetch(RUNTIME, WORK / "runtime", RUNTIME_SHA)
    must("mksquashfs", folder, WORK / "app.sqfs", "-root-owned", "-noappend", "-comp", "zstd")
    target = WORK / "Lab-Image-Program-x86_64.AppImage"
    target.write_bytes((WORK / "runtime").read_bytes() + (WORK / "app.sqfs").read_bytes())
    target.chmod(0o755)


def in_parallel(**jobs):
    failed = {}

    def one(name, job):
        began = time.time()
        try:
            job()
            say(f"{name}: ready after {time.time() - began:.0f} s")
        except Exception as error:
            failed[name] = str(error)
            say(f"{name}: FAILED: {error}")

    threads = {name: threading.Thread(target=one, args=(name, job), daemon=True) for name, job in jobs.items()}
    [t.start() for t in threads.values()]
    return threads, failed


# ------------------------------------------------------------------ the network namespaces

def ns(name, *command):
    return ["sudo", "nsenter", f"--net=/run/netns/{name}", *command]


def as_user(name, *command, **extra):
    env = [f"{k}={v}" for k, v in {**SESSION, **extra}.items()]
    return ns(name, "sudo", "-u", ME, "env", *env, *map(str, command))


def make_networks():
    steps = """ip netns add lab
ip netns add box
ip link add lab0 type veth peer name lab1 netns lab
ip addr add 10.99.0.1/24 dev lab0
ip link set lab0 up
ip -n lab link set lo up
ip -n lab addr add 10.99.0.2/24 dev lab1
ip -n lab link set lab1 up
ip -n lab route add default via 10.99.0.1
ip -n lab link add box1 type veth peer name box0 netns box
ip -n lab addr add 10.88.0.1/24 dev box1
ip -n lab link set box1 up
ip -n box link set lo up
ip -n box addr add 10.88.0.2/24 dev box0
ip -n box link set box0 up
ip -n box route add default via 10.88.0.1"""
    for step in steps.splitlines():
        must("sudo", *step.split())
    must(*ns("lab", "sysctl", "-qw", "net.ipv4.ip_forward=1"))
    # The same address translation Docker does for its containers.
    must(*ns("lab", "nft", "add", "table", "ip", "boxnat"))
    must(*ns("lab", "nft", "add", "chain", "ip", "boxnat", "post", "{ type nat hook postrouting priority 100 ; }"))
    must(*ns("lab", "nft", "add", "rule", "ip", "boxnat", "post", "ip", "saddr", "10.88.0.0/24", "masquerade"))
    must("sudo", "mkdir", "-p", "/etc/netns/lab")
    must("sudo", "sh", "-c", "echo nameserver 172.19.0.2 > /etc/netns/lab/resolv.conf")


def start_tunnel(config, log, name):
    path = OUT / f"config-{name}.json"
    path.write_text(json.dumps(config, indent=1))
    say("check:", run(WORK / "sing-box", "check", "-c", path))
    process = subprocess.Popen(ns("lab", str(WORK / "sing-box"), "run", "--disable-color", "-c", str(path)), stdout=subprocess.DEVNULL, stderr=open(OUT / f"singbox-{name}.err", "w"))
    for _ in range(60):
        time.sleep(0.5)
        if Path(log).exists() and "sing-box started" in sudo("cat", log)[1]:
            say("tunnel is up:", run(*ns("lab", "ip", "-br", "addr"))[1].replace("\n", " | "))
            return process
        if process.poll() is not None:
            break
    raise RuntimeError("the tunnel did not start: " + (OUT / f"singbox-{name}.err").read_text()[-600:])


def end(process):
    # These were started through sudo, so only root can stop them; sudo passes the signal on.
    if process.poll() is None:
        sudo("pkill", "-P", str(process.pid))
        sudo("kill", str(process.pid))


def stop_tunnel():
    sudo("pkill", "-x", "sing-box")
    time.sleep(2)


# ------------------------------------------------------------------ part A

def install(name, folder):
    target = APPS / folder / name
    must("sudo", "mkdir", "-p", target.parent)
    must("sudo", "cp", WORK / "labprog", target)
    must("sudo", "chmod", "755", target)
    must("sudo", "chown", "-R", ME, target.parent)
    return target


def exe_of(pattern):
    """What a normal user reads in /proc, the way the app would list running programs: path, control group, sandbox mark."""
    for entry in Path("/proc").iterdir():
        if entry.name.isdigit():
            try:
                command = (entry / "cmdline").read_bytes().replace(b"\0", b" ").decode(errors="replace")
                if re.search(pattern, command):
                    target = os.readlink(entry / "exe")
                    if not re.search(r"/(bash|dash|sudo|env|python[\d.]*|bwrap|nsenter|snap|snapd|snap-confine|flatpak|xdg-dbus-proxy)$", target):
                        group = (entry / "cgroup").read_text().strip().split("/")[-1]
                        return {"path": target, "group": re.sub(r"\d{3,}|[0-9a-f-]{36}", "N", group), "flatpak mark": (entry / "root/.flatpak-info").exists()}
            except OSError:
                pass
    return None


def part_a():
    cases, starts = [], []

    def case(ident, title, path, command=None, folder=None, **more):
        ip = common.NET + str(11 + len(cases))
        cases.append({"id": ident, "title": title, "ip": ip, "path": str(path), "folder": folder, "wrong": "/usr/bin/true", **more})
        if command:
            starts.append((ident, command(ip)))
        return ip

    browser = lambda ip: f"http://{ip}:8001/"
    chrome = lambda program, ident: lambda ip: as_user("lab", program, "--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir=/tmp/e5/profile-{ident}",
                                                       "--timeout=12000", "--dump-dom", browser(ip))
    direct = lambda program: lambda ip: as_user("lab", program, ip, "8001-8008")

    desktop = lambda name: next((l for l in Path(f"/usr/share/applications/{name}.desktop").read_text().splitlines() if l.startswith("Exec=")), "no entry") if Path(f"/usr/share/applications/{name}.desktop").exists() else "no menu entry"
    case("chrome", "Google Chrome, normal package", "/opt/google/chrome/chrome", chrome("google-chrome-stable", "chrome"), "^/opt/google/chrome/",
         listed="menu entry says " + desktop("google-chrome") + " (a script)", wrong="/opt/google/chrome/google-chrome")
    case("edge", "Microsoft Edge, normal package", "/opt/microsoft/msedge/msedge", chrome("microsoft-edge-stable", "edge"), "^/opt/microsoft/msedge/", listed="menu entry says " + desktop("microsoft-edge"))
    Path("/tmp/e5/ff-deb").mkdir()
    deb = next((p for p in ("/usr/lib/firefox/firefox", "/opt/firefox/firefox") if Path(p).exists()), "/usr/lib/firefox/firefox")
    case("ff-deb", "Firefox, normal package", deb, lambda ip: as_user("lab", deb, "--headless", "--no-remote", "--profile", "/tmp/e5/ff-deb", "--screenshot", "/tmp/e5/ff-deb.png", browser(ip)),
         f"^{os.path.dirname(deb)}/", listed=f"`which firefox` is {shutil.which('firefox')} -> {os.path.realpath(shutil.which('firefox') or '/')}")

    if Path("/snap/firefox/current").exists():
        revision = os.readlink("/snap/firefox/current")
        home = Path.home() / "e5-snap-profile"
        home.mkdir(exist_ok=True)
        case("ff-snap", f"Firefox as Snap (revision {revision})", f"/snap/firefox/{revision}/usr/lib/firefox/firefox",
             lambda ip: as_user("lab", "/snap/bin/firefox", "--headless", "--no-remote", "--profile", home, "--screenshot", home / "shot.png", browser(ip)),
             "^/snap/firefox/[^/]+/", listed="folder /snap/NAME/REVISION; the counter rule names another revision", wrong="/snap/firefox/1/usr/lib/firefox/firefox")
    if shutil.which("flatpak") and "org.mozilla.firefox" in run("flatpak", "list", "--app")[1]:
        case("ff-flatpak", "Firefox as Flatpak", "/app/lib/firefox/firefox-bin",
             lambda ip: as_user("lab", "flatpak", "run", "org.mozilla.firefox", "--headless", "--no-remote", "--screenshot", "/tmp/e5-flat.png", browser(ip)),
             "^/app/lib/firefox/", listed="path inside the sandbox, not on the disk of the computer", wrong="/var/lib/flatpak/app/org.mozilla.firefox/current/active/files/lib/firefox/firefox")
        case("flat-curl", "curl out of a Flatpak's shared runtime", "/usr/bin/curl",
             lambda ip: as_user("lab", "flatpak", "run", "--command=sh", "org.mozilla.firefox", "-c", f"for p in 1 2 3 4 5 6 7 8; do curl -s -m 10 http://{ip}:800$p/cli; done"),
             "^/usr/bin/", listed="same path as the program of the computer itself")
    if Path("/snap/firefox/current").exists():
        case("snap-shell", "bash out of the shared base of a Snap", "/usr/bin/bash", lambda ip: as_user("lab", "/snap/bin/snap" if Path("/snap/bin/snap").exists() else "/usr/bin/snap", "run", "--shell", "firefox", "-c",
             f"for p in 1 2 3 4 5 6 7 8; do (exec 3<>/dev/tcp/{ip}/800$p; printf 'GET /cli HTTP/1.0\\r\\n\\r\\n' >&3; head -c 300 <&3 | tail -n 1; echo); done"), "^/usr/bin/",
             listed="same path as the bash of the computer itself")
    case("host-curl", "curl of the computer, started by a shell script", "/usr/bin/curl",
         lambda ip: as_user("lab", "sh", "-c", f"for p in 1 2 3 4 5 6 7 8; do /usr/bin/curl -s -m 10 http://{ip}:800$p/cli; done"), "^/usr/bin/",
         listed="the script itself is not visible")
    python = os.path.realpath("/usr/bin/python3")
    case("python", "Python script", python, lambda ip: as_user("lab", "/usr/bin/python3", LAB / "labpy.py", ip, "8001-8008"), "^/usr/bin/", listed="interpreter behind /usr/bin/python3",
         wrong=["/usr/bin/python3", str(LAB / "labpy.py")])
    java = next(iter(sorted(Path("/usr/lib/jvm").glob("temurin-17*/bin/java"))), Path(shutil.which("java") or "/usr/bin/java").resolve())
    case("java", "Java program", java, lambda ip: as_user("lab", java, LAB / "LabJava.java", ip, "8001-8008"), f"^{java.parent.parent}/", listed="the Java runtime, not the program")
    long = install("a-very-long-program-name-for-this-test", "Long")
    case("long", "Name longer than 15 letters", long, direct(long), f"^{APPS}/Long/", wrong=["/x/a-very-long-pro"], listed="own program; the counter rule also has the name cut to 15 letters", cut=True)
    case("long15", "The same, rules from an old list that only has the first 15 letters", long, direct(long), None, wrong=[], listed="regex rule (?i)(^|[\\\\/])first15[^\\\\/]*$",
         names=[long.name[:15]], regex=r"(?i)(^|[\\/])" + re.escape(long.name[:15]) + r"[^\\/]*$", paths=[str(long)[:-len(long.name) + 15]],
         want={"exact": False, "name": False})
    blank = install("Big Name App", "Big Name")
    case("blank", "Name with blanks and capital letters, TCP and UDP", blank,
         lambda ip: as_user("lab", "sh", "-c", f'"$0" {ip} 8001-8008; "$0" -udp {ip} {common.UDP_PORT}', blank), f"^{APPS}/Big Name/", listed="own program", udp=True)
    helper, launcher = install("Real App", "Launcher/app-1.2.3"), install("Launcher", "Launcher")
    case("helper", "Program started through a helper (launcher)", helper, lambda ip: as_user("lab", launcher, "-spawn", helper, ip, "8001-8008"), f"^{APPS}/Launcher/",
         listed="the program that opens the connection; the counter rule names the launcher", wrong=str(launcher))
    link = APPS / "link-app"
    linked = install("linked-app", "Linked/2.0")
    sudo("ln", "-sfn", linked, link)
    case("link", "Started through a symbolic link", linked, direct(link), f"^{APPS}/Linked/", listed="target of the link; the counter rule names the link", wrong=str(link))
    root = install("root-app", "Root")
    case("root", "Program of another user (root)", root, lambda ip: ns("lab", str(root), ip, "8001-8008"), f"^{APPS}/Root/", listed="own program")
    boxed = install("boxed-app", "Boxed")
    case("container", "Program in a container (own network, address translation like Docker)", boxed, lambda ip: ns("box", str(boxed), ip, "8001-8008"), f"^{APPS}/Boxed/",
         listed="own program", seen=["(no program: process not found)"], want={k: False for k in common.PORTS})

    # AppImage: the first start runs before the tunnel, its path is what a list of running programs would give.
    image = WORK / "Lab-Image-Program-x86_64.AppImage"
    first = None
    if image.exists():
        first = subprocess.Popen(as_user("lab", image, "-sleep", "200"), stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        time.sleep(3)
        old = (exe_of(r"lab-image-program -sleep") or {"path": "/tmp/.mount_unknown/usr/bin/lab-image-program"})["path"]
        say("AppImage, first start:", old)
        mount = r"^/tmp/\.mount_Lab-Im[^/]{6}/"
        case("appimage", "AppImage, second start, rule from the first start", old, direct(image), mount, listed="/proc of the first start, read as normal user",
             seen=[re.sub(r"_Lab-Im[^/]*/", "_Lab-Im??????/", old)], want={"exact": False, "regex": False})
        case("appimage-x", "AppImage without FUSE (unpacks itself)", old, lambda ip: as_user("lab", image, ip, "8001-8008", APPIMAGE_EXTRACT_AND_RUN="1"), mount,
             listed="as above", seen=["/tmp/appimage_extracted_????????????????????????????????/usr/bin/lab-image-program"], want={"exact": False, "regex": False, "folder": False})

    # Replaced on disk while running. The program waits for lines on its input.
    waiting = {}
    for ident, how in (("gone", "deleted and written new"), ("over", "new file moved over it (as dpkg does)"), ("aside", "old file moved aside, new one put in its place")):
        program = install(f"replace-{ident}", f"Replace-{ident}")
        waiting[ident] = (program, subprocess.Popen(as_user("lab", program, "-stdin"), stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True))
        aside = ident == "aside"
        case("r-" + ident, f"Replaced while running: {how}", program, None, f"^{APPS}/Replace-{ident}/", listed="path before the change",
             seen=str(program) + (".old" if aside else ""), want={"exact": False, "regex": False, "name": False, "old": False} if aside else {})

    six = install("six-app", "Six")
    case("six", "IPv6 connection", six, None, f"^{APPS}/Six/", listed="own program")
    cases[-1]["ip"] = common.NET6 + "15"
    starts.append(("six", direct(six)(cases[-1]["ip"])))
    stress = common.stress_cases(lambda ident: install("stress-" + ident, "Stress"),
                                 ("foreign", "Container: 50 starts, one connection each", "tcp", 50, lambda ip: [ip, "8001"], "mark"))

    log, socks = "/tmp/e5/a.log", OUT / "socks-a.jsonl"
    config = common.build_config(cases + stress, ("127.0.0.1", 9250), {"stack": "gvisor", "strict_route": True}, log)
    cut = next(c for c in cases if c.get("cut"))
    config["route"]["rules"].insert(0, {"ip_cidr": [cut["ip"] + "/32"], "port": [8006], "process_name": [long.name[:15]], "outbound": "long~wrong"})
    config["route"]["final"] = "none"
    fake = subprocess.Popen(ns("lab", "sudo", "-u", ME, "python3", str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(socks)), stdout=subprocess.DEVNULL, stderr=open(OUT / "fakesocks.err", "w"))
    start_tunnel(config, log, "a")
    began = time.time()
    jobs = {}
    for ident, command in starts:
        jobs[ident] = subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=open(WORK / f"out-{ident}.txt", "w"), stderr=subprocess.STDOUT)
    for ident, (program, process) in waiting.items():
        new, keep = WORK / f"new-{ident}", str(program) + ".old"
        shutil.copy(WORK / "labprog", new)
        if ident == "gone":
            program.unlink()
            shutil.copy(new, program)
        elif ident == "over":
            shutil.copy(new, str(program) + ".new")
            os.replace(str(program) + ".new", program)
        else:
            os.rename(program, keep)
            shutil.copy(new, program)
        process.stdin.write(next(c["ip"] for c in cases if c["id"] == "r-" + ident) + " 8001-8008\n")
        process.stdin.flush()

    # What a normal user reads in /proc for the browsers, to compare with what sing-box sees as root.
    views = {}
    while time.time() - began < 75 and any(job.poll() is None for job in jobs.values()):
        for ident in ("ff-snap", "ff-flatpak", "ff-deb"):
            views.setdefault(ident, None)
            wanted = next((c["ip"] for c in cases if c["id"] == ident), None)
            if wanted and not views[ident]:
                views[ident] = exe_of(r"firefox.*" + re.escape(wanted))
        time.sleep(0.5)
    late = [ident for ident, job in jobs.items() if job.poll() is None]
    say(f"programs done after {time.time() - began:.0f} s, still running: {late}")
    for process in [*jobs.values(), *(p for _, p in waiting.values()), first]:
        if process:
            end(process)
    began = time.time()
    common.run_stress(stress, ns("lab"), ns("box", stress[-1]["path"]), say)
    say(f"stress done after {time.time() - began:.0f} s")
    end(fake)
    run("flatpak", "kill", "org.mozilla.firefox")
    sudo("pkill", "-f", "e5-snap-profile")
    stop_tunnel()
    sudo("chmod", "644", log)
    for ident in jobs:
        text = (WORK / f"out-{ident}.txt").read_text(errors="replace").strip()
        say(f"output of {ident}:", text[-300:].replace("\n", " | "))
    (OUT / "log-a.txt").write_text("".join(common.lab_lines(log, [c["ip"] for c in cases])))
    rows = common.evaluate(cases, log, socks)
    for row in rows:    # random parts of the paths
        masked = [re.sub(r"extracted_[0-9a-f]{32}", "extracted_" + "?" * 32, re.sub(r"_Lab-Im[^/]{6}/", "_Lab-Im??????/", p)) for p in row["seen_paths"]]
        row["path_ok"] = masked == common.listed(row["expected_seen"])
    (OUT / "result-a.json").write_text(json.dumps({"rows": rows, "as normal user": views}, indent=1))
    release = re.search(r'PRETTY_NAME="(.*?)"', Path("/etc/os-release").read_text())[1]
    text = common.table(rows, f"Part A, Linux ({release}, sing-box 1.14.9, tunnel in a network namespace)")
    text += "\nRead in /proc by the normal user: " + "; ".join(f"{k}: `{v}`" for k, v in views.items()) + "\n"
    SECTIONS.append(text)
    numbers, text = common.tally(stress, log, socks)
    (OUT / "result-stress.json").write_text(json.dumps(numbers, indent=1))
    SECTIONS.append(text)
    (OUT / "log-stress.txt").write_text("".join(common.lab_lines(log, [c["ip"] for c in stress], 60000)[-3000:]))


# ------------------------------------------------------------------ part B

TORS = {"a": (9150, ""), "b": (9160, "ConfluxEnabled 0\n"), "c": (9170, ""), "d": (9180, "ConfluxEnabled 0\n"), "e": (9190, "ConfluxEnabled 0\nMaxClientCircuitsPending 128\n")}


def start_tor(letter):
    folder, data, (port, extra) = WORK / "tor", WORK / f"tor-data-{letter}", TORS[letter]
    data.mkdir(mode=0o700)
    torrc = f"""DataDirectory {data}
SocksPort 10.99.0.1:{port}
SocksPort 10.99.0.1:{port + 2} NoIsolateSOCKSAuth
SocksPort 10.99.0.1:{port + 3} KeepAliveIsolateSOCKSAuth
ControlPort 127.0.0.1:{port + 1}
CookieAuthentication 1
GeoIPFile {folder}/data/geoip
GeoIPv6File {folder}/data/geoip6
{extra}"""
    (OUT / f"torrc-{letter}").write_text(torrc)
    return subprocess.Popen([folder / "tor/tor", "-f", OUT / f"torrc-{letter}"], env={**os.environ, "LD_LIBRARY_PATH": str(folder / "tor")}, stdout=open(WORK / f"tor-{letter}.log", "w"), stderr=subprocess.STDOUT)


def tor_log(letter):
    """Tor's own messages without addresses and fingerprints, and without the usual start."""
    text = (WORK / f"tor-{letter}.log").read_text(errors="replace")
    text = re.sub(r"\$?[0-9A-F]{40}(~\w+)?", "(relay)", re.sub(r"\b\d+\.\d+\.\d+\.\d+\b|\[[0-9a-f:]+\]", "(address)", text))
    (OUT / f"tor-{letter}.log").write_text(re.sub(r"(?m)^.*(Bootstrapped|Opened|Opening|You configured).*\n", "", text))


def torlab(mode, heading, out, limit, letter="a", **more):
    port = TORS[letter][0]
    options = {"control": port + 1, "cookie": str(WORK / f"tor-data-{letter}/control_auth_cookie"), "host": "10.99.0.1", "socks": port, "plain": port + 2, "keep": port + 3,
               "heading": heading, "out": str(OUT / out), **more}
    path = WORK / f"{out}.options.json"
    path.write_text(json.dumps(options))
    try:
        subprocess.run([sys.executable, str(LAB / "torlab.py"), mode, str(path)], timeout=limit, check=False, stdout=open(OUT / f"{out}.log", "w"), stderr=subprocess.STDOUT)
    except subprocess.TimeoutExpired:
        say(out, "took too long")
    say(out, "done")
    done = OUT / f"{out}.md"
    return done.read_text() if done.exists() else f"### {heading}\n\nNo result, see {out}.log.\n"


def end_to_end():
    apps = []
    for number in range(1, 31):
        program = install(f"app-{number:02d}", "Thirty")
        apps.append({"id": f"app-{number:02d}", "path": str(program), "args": ["-get", "https://check.torproject.org/api/ip"], "token": os.urandom(12).hex()})
    stranger = install("no-rule", "Thirty")
    log = "/tmp/e5/e2e.log"
    way = {"type": "socks", "server": "10.99.0.1", "server_port": TORS["b"][0], "version": "5", "network": "tcp"}
    config = {
        "log": {"level": "debug", "output": log, "timestamp": True},
        "dns": {"servers": [{"type": "fakeip", "tag": "fake", "inet4_range": "198.18.0.0/15"}, {"type": "tcp", "tag": "through-tor", "server": "1.1.1.1", "detour": "tor"}],
                "rules": [{"query_type": ["A", "AAAA"], "server": "fake"}], "final": "through-tor", "strategy": "ipv4_only"},
        "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30"], "auto_route": True, "strict_route": True, "dns_mode": "disabled", "stack": "gvisor"}],
        "outbounds": [{**way, "tag": "tor"}] + [{**way, "tag": "tor-" + a["id"], "username": "<torS0X>0", "password": a["token"]} for a in apps] + [{"type": "direct", "tag": "direct"}],
        "route": {"auto_detect_interface": True, "default_domain_resolver": "through-tor", "find_process": True,
                  "rules": [{"port": 53, "action": "hijack-dns"}] + [
                      rule for a in apps for rule in ({"process_path": [a["path"]], "network": "udp", "action": "reject"}, {"process_path": [a["path"]], "outbound": "tor-" + a["id"]})],
                  "final": "tor"},
    }
    start_tunnel(config, log, "e2e")
    # 'ip netns exec' puts the name server of the namespace in place, so names go through the tunnel as well.
    prefix = ["sudo", "ip", "netns", "exec", "lab", "sudo", "-u", ME]
    text = torlab("apps", "Part B, Linux: 30 programs through the tunnel to the same Tor (ConfluxEnabled 0)", "result-e2e", 330, letter="b",
                  plan={"apps": apps, "prefix": prefix, "kill": ["sudo", "pkill", "-P"], "slow": True})
    code, answer = run(*prefix, stranger, "-get", "https://check.torproject.org/api/ip", limit=110)
    text += f"\nProgram without a rule of its own (takes the way without a login): {'came out as Tor' if 'true' in answer else answer[-200:]}\n"
    stop_tunnel()
    sudo("chmod", "644", log)
    kept = [re.sub(r"^\S+ \S+ \S+ ", "", line) for line in Path(log).read_text(errors="replace").splitlines() if "app-07" in line or "no-rule" in line]
    (OUT / "log-e2e.txt").write_text("\n".join(kept[:200]))
    SECTIONS.append(text)


def only_some_apps():
    """'Only some apps' as a whole. What really leaves the computer, with and without the rule for datagrams without a program?"""
    chosen, other = install("Chosen App", "Chosen"), install("Other App", "Other")
    udp = str(common.UDP_PORT)
    kinds = [
        # name, who, command, on the wire without the rule, with the rule
        ("Chosen program, TCP", ns("lab"), chosen, lambda ip: [ip, "8001"], 1, "tcp", False, False),
        ("Chosen program, 30 UDP sockets that stay open", ns("lab"), chosen, lambda ip: ["-udpopen", "udp4", ip, udp, "30"], 1, "udp", False, False),
        ("Chosen program, 50 starts, one datagram, ends at once", ns("lab"), chosen, lambda ip: ["-udpexit", ip, udp, "0"], 50, "udp", True, False),
        ("Chosen program, 50 datagrams, every socket closed at once", ns("lab"), chosen, lambda ip: ["-udpclose", ip, udp, "50"], 1, "udp", True, False),
        ("Other program, TCP", ns("lab"), other, lambda ip: [ip, "8001"], 1, "tcp", True, True),
        ("Other program, 30 UDP sockets that stay open", ns("lab"), other, lambda ip: ["-udpopen", "udp4", ip, udp, "30"], 1, "udp", True, True),
        ("Other program, 50 datagrams, every socket closed at once (LIMIT)", ns("lab"), other, lambda ip: ["-udpclose", ip, udp, "50"], 1, "udp", True, False),
        ("Container, TCP", ns("box"), other, lambda ip: [ip, "8001"], 1, "tcp", True, True),
        ("Container, 30 UDP sockets that stay open (LIMIT)", ns("box"), other, lambda ip: ["-udpopen", "udp4", ip, udp, "30"], 1, "udp", True, False),
    ]
    folder = [f"^{re.escape(str(chosen.parent))}/"]
    # The computer itself answers for the test addresses, so nothing of this leaves the machine.
    sudo("ip", "route", "add", "local", "203.0.113.0/24", "dev", "lo")
    counts, socks = Path("/tmp/e5/wire.json"), OUT / "socks-apps.jsonl"
    sniffer = subprocess.Popen(["sudo", "python3", str(LAB / "common.py"), "sniff", "lab0", str(counts)])
    fake = subprocess.Popen(ns("lab", "sudo", "-u", ME, "python3", str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(socks)), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(2)
    way = {"type": "socks", "server": "127.0.0.1", "server_port": 9250, "version": "5", "network": "tcp"}
    addresses = {}
    for number, rule in enumerate((False, True)):
        config = {
            "log": {"level": "debug", "output": f"/tmp/e5/apps-{number}.log", "timestamp": True},
            "dns": {"servers": [{"type": "local", "tag": "network"}]},
            "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30"], "auto_route": True, "strict_route": True, "dns_mode": "disabled", "stack": "gvisor"}],
            "outbounds": [{**way, "tag": "tor-chosen", "username": "<torS0X>0", "password": "token-of-the-chosen-app"}, {"type": "direct", "tag": "direct"}],
            "route": {"auto_detect_interface": True, "default_domain_resolver": "network", "find_process": True, "final": "direct", "rules": [
                {"process_path_regex": folder, "network": "udp", "action": "reject"},
                {"process_path_regex": folder, "outbound": "tor-chosen"}] + ([
                    {"type": "logical", "mode": "and", "rules": [{"network": "udp"}, {"process_path_regex": ["."], "invert": True}], "action": "reject"}] if rule else [])},
        }
        start_tunnel(config, f"/tmp/e5/apps-{number}.log", "only-some-apps" if rule else "only-some-apps-without-rule")
        jobs = []
        for index, (title, prefix, program, arguments, starts, _, _, _) in enumerate(kinds):
            ip = addresses[index, rule] = common.NET + str(131 + 20 * number + index)
            jobs += [subprocess.Popen([*prefix, str(program), *arguments(ip)], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) for _ in range(starts)]
        for job in jobs:
            try:
                job.wait(40)
            except subprocess.TimeoutExpired:
                end(job)
        time.sleep(2)
        stop_tunnel()
    time.sleep(1)
    end(sniffer)
    end(fake)
    sudo("ip", "route", "del", "local", "203.0.113.0/24", "dev", "lo")
    wire = json.loads(counts.read_text())
    logins = [json.loads(line) for line in socks.read_text().splitlines()]
    lines = ["### Linux, 'only some apps' as a whole: packets on the wire (raw capture on the other end of the network card)", "",
             "Counter test: the same without the last rule. Expected 'something' or 'nothing' on the wire.", "",
             "| Case | Without the rule: expected | seen | With the rule: expected | seen | Through Tor with its login | Passed |", "|---|---|---|---|---|---|---|"]
    word = {True: "something", False: "nothing"}
    for index, (title, _, _, _, _, protocol, off, on) in enumerate(kinds):
        seen = [wire.get(f"{addresses[index, rule]} {protocol}", 0) for rule in (False, True)]
        tor = [sum(entry["host"] == addresses[index, rule] and entry["password"] == "token-of-the-chosen-app" for entry in logins) for rule in (False, True)]
        good = [bool(n) for n in seen] == [off, on] and all(bool(n) == title.startswith("Chosen program, TCP") for n in tor)
        lines.append(f"| {title} | {word[off]} | {seen[0]} | {word[on]} | {seen[1]} | {tor[0]} and {tor[1]} | {'yes' if good else 'NO'} |")
    SECTIONS.append("\n".join(lines) + "\n")


def write_result():
    (OUT / "result.md").write_text("# E5, Linux job\n\n" + "\n\n".join(SECTIONS))


def main():
    WORK.mkdir(mode=0o755)
    sudo("sysctl", "-qw", "kernel.apparmor_restrict_unprivileged_userns=0")
    say("linger:", sudo("loginctl", "enable-linger", ME))
    build = lambda: (build_program(), build_appimage())
    threads, failed = in_parallel(tor=get_tor, singbox=get_singbox, program=build, snap=get_snap, flatpak=get_flatpak)
    make_networks()
    threads["tor"].join(200)
    tors, answers, labs = {}, {}, []
    if "tor" not in failed:
        tors = {letter: start_tor(letter) for letter in TORS}
        plans = [("a", "Part B, Linux: counter test, Tor as it comes (Conflux on)", {"steps": ["pinned", "stable"], "conflux": "on"}),
                 ("b", "Part B, Linux: Tor with ConfluxEnabled 0", {"steps": ["again", "plain", "close", "renew", "forms", "pinned", "stable", "age"]}),
                 ("c", "Part B, Linux: 100 logins at once on a fresh Tor", {"steps": ["crowd", "live"], "crowd": 100, "wait": 60, "title": "100 at once", "conflux": "on"}),
                 ("d", "Part B, Linux: 100 logins, two per second, on a fresh Tor", {"steps": ["crowd", "burst"], "crowd": 100, "gap": 0.5, "wait": 150, "title": "100, two per second"}),
                 ("e", "Part B, Linux: 100 logins at once on a fresh Tor with MaxClientCircuitsPending 128", {"steps": ["crowd"], "crowd": 100, "wait": 130, "title": "100 at once, 128 pending"})]
        for letter, heading, more in plans:
            job = threading.Thread(target=lambda l=letter, h=heading, m=more: answers.update({l: torlab("main", h, "result-b-" + l, 700, letter=l, **m)}), daemon=True)
            job.start()
            labs.append(job)
    for name, limit in (("singbox", 200), ("program", 330), ("snap", 400), ("flatpak", 500)):
        threads[name].join(limit)
        if threads[name].is_alive():
            say(name, "is still not ready, going on without it")
    if failed:
        SECTIONS.append("Preparation failed: " + json.dumps(failed) + "\n")
    try:
        part_a()
    except Exception:
        traceback.print_exc()
        SECTIONS.append("Part A stopped: " + traceback.format_exc()[-600:])
        stop_tunnel()
    write_result()
    try:
        only_some_apps()
    except Exception:
        traceback.print_exc()
        SECTIONS.append("'Only some apps' stopped: " + traceback.format_exc()[-600:])
        stop_tunnel()
    write_result()
    for job in labs:
        job.join(720)
    SECTIONS.extend(answers[letter] for letter in sorted(answers))
    write_result()
    if tors:
        try:
            end_to_end()
        except Exception:
            traceback.print_exc()
            SECTIONS.append("End to end stopped: " + traceback.format_exc()[-600:])
            stop_tunnel()
        for letter, tor in tors.items():
            tor.kill()
            tor_log(letter)
    write_result()
    say("all done")


if __name__ == "__main__":
    main()
