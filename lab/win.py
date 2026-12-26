"""Experiment E5 on Windows: which program does sing-box see, and a short try of the own way. GitHub's machine only.

The tunnel only takes the documentation range 203.0.113.0/24 (part A) and the fake addresses (part B), so the
programs of the runner never enter it. A second process ends the tunnel program after a fixed time in any case."""
import collections
import ctypes
import io
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import tarfile
import threading
import time
import traceback
import winreg
from pathlib import Path

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit(0)
if sys.argv[1:2] == ["watchdog"]:
    time.sleep(int(sys.argv[2]))
    subprocess.run(["taskkill", "/F", "/FI", "IMAGENAME eq sing-box.exe", "/PID", sys.argv[3]], capture_output=True, check=False)
    sys.exit(0)
sys.path.insert(0, str(Path(__file__).parent))
import common  # noqa: E402

LAB, OUT, WORK, APPS = Path(__file__).parent.resolve(), Path("out").resolve(), Path(r"C:\e5"), Path(r"C:\Lab Programs")
SYSTEM = Path(r"C:\Windows\System32")
BUNDLE = "tor-expert-bundle-windows-x86_64-16.0.4.tar.gz"
SING = "sing-box-1.14.9-windows-amd64.zip"
SING_SHA = "51fe912f6b357aca1863a747e9e521603c922fdc1557eecbef5f1271186c76f1"
SECTIONS, START = [], time.time()
TOGETHER = os.environ.get("LAB_PART", "").startswith("together")


TRACE = Path(r"C:\e5r")


def say(*words):
    print(f"{time.time() - START:6.1f}", *words, flush=True)
    if (TRACE / "trace").exists():      # the same straight to the disk, for a machine that disappears
        with open(TRACE / "trace" / "steps.txt", "a", encoding="utf-8") as file:
            file.write(time.strftime("%H:%M:%S", time.gmtime()) + f" {time.time() - START:6.1f} " + " ".join(map(str, words))[:400] + "\n")
            file.flush()
            os.fsync(file.fileno())


def run(*command, limit=120, **options):
    try:
        done = subprocess.run([str(c) for c in command], capture_output=True, timeout=limit, check=False, stdin=subprocess.DEVNULL, **options)
        raw = done.stdout + done.stderr
        return done.returncode, (raw.decode("utf-16-le", "replace") if raw[1:2] == b"\0" else raw.decode(errors="replace")).strip()
    except subprocess.TimeoutExpired:
        return -1, "timeout"


def must(*command, **options):
    code, text = run(*command, **options)
    if code:
        raise RuntimeError(f"{' '.join(map(str, command))[:160]} -> {code}: {text[-500:]}")
    return text


def sha(path):
    import hashlib
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def fetch(url, target, wanted=None):
    must(SYSTEM / "curl.exe", "-fsSL", "--retry", "4", "--retry-all-errors", "--connect-timeout", "20", "-o", target, url, limit=240)
    if wanted and sha(target) != wanted:
        raise RuntimeError(f"wrong SHA-256 of {target}")
    return target


# ------------------------------------------------------------------ preparation

def get_tor():
    folder = WORK / "tor"
    folder.mkdir()
    for base in ("https://dist.torproject.org/torbrowser/16.0.4/", "https://archive.torproject.org/tor-package-archive/torbrowser/16.0.4/"):
        try:
            sums = fetch(base + "sha256sums-signed-build.txt", folder / "sums.txt")
            fetch(base + BUNDLE, folder / BUNDLE)
            break
        except RuntimeError as error:
            say(error)
    if sha(folder / BUNDLE) != next(line.split()[0] for line in sums.read_text().splitlines() if line.endswith(BUNDLE)):
        raise RuntimeError("wrong SHA-256 of the Tor bundle")
    must(SYSTEM / "tar.exe", "-xf", folder / BUNDLE, "-C", folder)


def get_singbox():
    fetch(f"https://github.com/SagerNet/sing-box/releases/download/v1.14.9/{SING}", WORK / SING, SING_SHA)
    must(SYSTEM / "tar.exe", "-xf", WORK / SING, "-C", WORK, "--strip-components=1")


def build(system, target):
    must("go", "build", "-trimpath", "-o", target, ".", cwd=LAB / "prog", env={**os.environ, "CGO_ENABLED": "0", "GOOS": system, "GOARCH": "amd64"}, limit=300)


def package():
    say("package:", must("powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", LAB / "package.ps1", WORK / "labprog.exe", WORK, limit=200)[-300:])


def wsl():
    """Two very small Linux systems made of nothing but the test program."""
    image = WORK / "rootfs.tar"
    with tarfile.open(image, "w") as tar:
        for name in ("bin", "etc", "root", "tmp", "proc", "sys", "dev", "mnt", "run", "usr", "var"):
            entry = tarfile.TarInfo(name)
            entry.type, entry.mode = tarfile.DIRTYPE, 0o755
            tar.addfile(entry)
        for name, data, mode in (("etc/passwd", b"root:x:0:0:root:/root:/labprog\n", 0o644), ("etc/group", b"root:x:0:\n", 0o644),
                                 ("labprog", (WORK / "labprog-linux").read_bytes(), 0o755)):
            entry = tarfile.TarInfo(name)
            entry.size, entry.mode = len(data), mode
            tar.addfile(entry, io.BytesIO(data))
    say("wsl:", run("wsl.exe", "--version", limit=30)[1].replace("\r", "").replace("\n", " | ")[:200])
    for version in ("1", "2"):
        say(f"wsl {version} is imported now")
        say(f"wsl {version}:", run("wsl.exe", "--import", "lab" + version, WORK / ("wsl" + version), image, "--version", version, limit=90))
        say(f"wsl {version} is started now")
        say(f"wsl {version} starts:", run("wsl.exe", "-d", "lab" + version, "--exec", "/labprog", "-sleep", "1", limit=60))


def programs():
    build("windows", WORK / "labprog.exe")
    build("linux", WORK / "labprog-linux")
    say("test programs built, store package and WSL begin")
    both = [threading.Thread(target=guarded, args=(name, job)) for name, job in (("package", package), ("wsl", wsl))]
    [t.start() for t in both]
    [t.join() for t in both]


FAILED = {}


def guarded(name, job):
    began = time.time()
    try:
        job()
        say(f"{name}: ready after {time.time() - began:.0f} s")
    except Exception as error:
        FAILED[name] = str(error)[-500:]
        say(f"{name}: FAILED: {error}")


# ------------------------------------------------------------------ tunnel

def start_tunnel(config, log, name, most):
    path = OUT / f"config-{name}.json"
    path.write_text(json.dumps(config, indent=1))
    say("check:", run(WORK / "sing-box.exe", "check", "-c", path))
    process = subprocess.Popen([WORK / "sing-box.exe", "run", "--disable-color", "-c", str(path)], stdout=subprocess.DEVNULL, stderr=open(OUT / f"singbox-{name}.err", "w"), creationflags=subprocess.CREATE_NEW_PROCESS_GROUP)
    subprocess.Popen([sys.executable, __file__, "watchdog", str(most), str(process.pid)], creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP, close_fds=True)
    for _ in range(80):
        time.sleep(0.5)
        if Path(log).exists() and "sing-box started" in Path(log).read_text(errors="replace"):
            time.sleep(2)
            say("tunnel started:", name)
            return process
        if process.poll() is not None:
            break
    process.kill()
    raise RuntimeError("the tunnel did not start: " + (OUT / f"singbox-{name}.err").read_text()[-600:])


def stop_tunnel(process, name="", clean=False):
    """Hard (TerminateProcess), or clean (Ctrl+Break, the program takes its adapter and routes away itself)."""
    say("tunnel stops:", name, "clean" if clean else "hard")
    alone = False
    if clean:
        try:
            process.send_signal(signal.CTRL_BREAK_EVENT)
            process.wait(15)
            alone = True
        except (subprocess.TimeoutExpired, OSError) as error:
            say("clean end did not work:", type(error).__name__)
    process.kill()
    process.wait()
    say("tunnel stopped:", name)
    return alone


def tree(pid):
    subprocess.run(["taskkill", "/F", "/T", "/PID", str(pid)], capture_output=True, check=False)


def install(folder, name):
    target = APPS / folder / name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy(WORK / "labprog.exe", target)
    return target


def app_path(name):
    """Where Windows itself says an installed program is (App Paths)."""
    for root in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
        try:
            return winreg.QueryValue(root, r"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths" + "\\" + name).strip('"')
        except OSError:
            pass
    return None


def pattern(path):
    return "(?i)^" + re.escape(str(path)) + r"\\"


def part_a():
    cases, starts = [], []

    def case(ident, title, path, command=None, folder=None, **more):
        ip = common.NET + str(11 + len(cases))
        cases.append({"id": ident, "title": title, "ip": ip, "path": str(path), "folder": pattern(folder) if folder and not str(folder).startswith("(?i)") else folder,
                      "wrong": r"C:\Windows\explorer.exe", **more})
        if command:
            starts.append((ident, command(ip)))
        return ip

    own = lambda program: lambda ip: [str(program), ip, "8001-8008"]
    for ident, title, name in (("chrome", "Google Chrome", "chrome.exe"), ("edge", "Microsoft Edge", "msedge.exe")):
        found = app_path(name)
        case(ident, title, found, lambda ip: [found, "--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir={WORK}\\profile-{ident}", "--timeout=12000", "--dump-dom", f"http://{ip}:8001/"],
             Path(found).parent, listed="App Paths in the registry")
    firefox = app_path("firefox.exe")
    (WORK / "ff").mkdir()
    case("firefox", "Mozilla Firefox", firefox, lambda ip: [firefox, "-headless", "-no-remote", "-profile", str(WORK / "ff"), "-screenshot", str(WORK / "ff.png"), f"http://{ip}:8001/"],
         Path(firefox).parent, listed="App Paths in the registry")

    if (WORK / "package.json").exists():
        store = json.loads((WORK / "package.json").read_text(encoding="utf-8-sig"))
        name, publisher = store["family"].rsplit("_", 1)
        case("store", "Store package (MSIX) after an update, started by its short name", store["1.1.0.0"] + r"\Store Program.exe", lambda ip: [store["alias"], ip, "8001-8008"],
             "(?i)" + r"^C:\\Program Files\\WindowsApps\\" + re.escape(name) + r"_[^\\]+_" + re.escape(publisher) + r"\\",
             listed="Get-AppxPackage InstallLocation; folder rule = package name and publisher without the version; the counter rule names the path of the version before",
             wrong=[store["1.0.0.0"] + r"\Store Program.exe", store["alias"]])
    code, winget = run("powershell", "-NoProfile", "-Command", "(Get-AppxPackage Microsoft.DesktopAppInstaller).InstallLocation", limit=60)
    if winget:
        def ask_winget(ip):
            script = "; ".join(f"winget source add --name lab{p} --arg https://{ip}:{p} --type Microsoft.Rest --accept-source-agreements --disable-interactivity" for p in common.PORTS.values())
            return ["powershell", "-NoProfile", "-Command", script]
        case("winget", "A program of Microsoft's store (winget)", winget + r"\winget.exe", ask_winget,
             "(?i)" + r"^C:\\Program Files\\WindowsApps\\Microsoft\.DesktopAppInstaller_[^\\]+_8wekyb3d8bbwe\\", listed="Get-AppxPackage InstallLocation")
    else:
        say("no winget on this machine:", code)

    blank = install("Big Name App", "Big Name App.exe")
    case("blank", "Name with blanks and capital letters, TCP", blank, own(blank), blank.parent, listed="path on the disk")
    udp = install("Datagram App", "Datagram App.exe")
    case("udp", "The same with UDP as well", udp, lambda ip: ["cmd.exe", "/c", "start", "/b", "", str(udp), "-udp", ip, str(common.UDP_PORT), "&", str(udp), ip, "8001-8008"], udp.parent, listed="path on the disk", udp=True)
    other = install("Case App", "Case App.exe")
    case("othercase", "Started with a path in other upper and lower case", other, own(common.swap(str(other))), other.parent, listed="path on the disk, not the one it was started with")
    short = install("Short Name Folder", "Short Name App.exe")

    def short_form(path):
        buffer = ctypes.create_unicode_buffer(600)
        ctypes.windll.kernel32.GetShortPathNameW(str(path), buffer, 600)
        return buffer.value or str(path)

    brief = short_form(short)
    say("short path differs:", brief != str(short))
    # One alternative per part of the path: (Long Name|LONGNA~1). That also finds paths that are short only in part.
    parts, both_forms = [short.drive], [re.escape(short.drive)]
    for part in short.parts[1:]:
        parts.append(part)
        tiny = short_form("\\".join(parts)).split("\\")[-1]
        both_forms.append(re.escape(part) if tiny == part else f"({re.escape(part)}|{re.escape(tiny)})")
    mixed = str(short.parent) + "\\" + brief.split("\\")[-1]
    case("short", "Started with its short path (8.3), rules from the long path", short, own(brief), short.parent, listed="path on the disk", seen=brief,
         want={k: False for k in common.PORTS})
    case("shortboth", "The same, rules with both forms", short, own(brief), "(?i)^" + r"\\".join(both_forms[:-1]) + r"\\", listed="long path and GetShortPathName; patterns with both forms of every part", seen=brief,
         paths=[str(short), brief], names=[short.name, brief.split("\\")[-1]], regex="(?i)^" + r"\\".join(both_forms) + "$", want={"old": False})
    case("shortpart", "Only the file name short, rules with both forms", short, own(mixed), "(?i)^" + r"\\".join(both_forms[:-1]) + r"\\", listed="as above", seen=mixed,
         paths=[str(short), brief], names=[short.name, brief.split("\\")[-1]], regex="(?i)^" + r"\\".join(both_forms) + "$", want={"exact": False, "old": False})
    drive = install("Drive Letter App", "Drive Letter App.exe")
    run("subst", "X:", APPS)
    case("subst", "Started from a drive letter made with subst", drive, own(r"X:\Drive Letter App\Drive Letter App.exe"), drive.parent, listed="real path; the counter rule names the X: path",
         wrong=r"X:\Drive Letter App\Drive Letter App.exe")
    remote = install("Share App", "Share App.exe")
    case("share", "Started from a network folder", r"\\localhost\C$\Lab Programs\Share App\Share App.exe", own(r"\\localhost\C$\Lab Programs\Share App\Share App.exe"), r"(?i)^\\\\localhost\\C\$\\Lab Programs\\", listed="network path; the counter rule names the path on the disk",
         wrong=str(remote))
    real = install(r"Junction App\2.0", "Junction App.exe")
    run("cmd.exe", "/c", "mklink", "/J", str(APPS / "Junction App" / "current"), str(real.parent))
    case("junction", "Started through a folder link (as Scoop does)", real, own(APPS / "Junction App" / "current" / real.name), APPS / "Junction App", listed="real folder; the counter rule names the link",
         wrong=str(APPS / "Junction App" / "current" / real.name))
    target = install("Link App", "Link App.exe")
    os.symlink(target, WORK / "link-app.exe")
    case("symlink", "Started through a file link (as winget does)", target, own(WORK / "link-app.exe"), target.parent, listed="real file; the counter rule names the link", wrong=str(WORK / "link-app.exe"))
    child, launcher = install(r"Launcher App\app-1.2.3", "Real App.exe"), install("Launcher App", "Launcher.exe")
    case("helper", "Started through a helper (launcher)", child, lambda ip: [str(launcher), "-spawn", str(child), ip, "8001-8008"], launcher.parent, listed="the program that opens the connection; the counter rule names the launcher", wrong=str(launcher))
    system = install("System App", "System App.exe")
    case("system", "Program running as SYSTEM", system, lambda ip: ["cmd.exe", "/c", "schtasks", "/create", "/f", "/tn", "e5lab", "/sc", "once", "/st", "00:00", "/ru", "SYSTEM", "/tr", f'"{system}" {ip} 8001-8008', "&", "schtasks", "/run", "/tn", "e5lab"],
         system.parent, listed="path on the disk")
    case("service", "Service in svchost (background transfer, BITS)", SYSTEM / "svchost.exe", lambda ip: ["powershell", "-NoProfile", "-Command",
         f"foreach ($p in 8001..8008) {{ Start-BitsTransfer -Asynchronous -Priority Foreground -Source http://{ip}:$p/file -Destination {WORK}\\bits$p }}; Start-Sleep 25; Get-BitsTransfer | Remove-BitsTransfer"],
         SYSTEM, listed="shared by all services of this kind")
    case("files", "Windows file sharing (kernel)", ":System", lambda ip: ["cmd.exe", "/c", "dir", rf"\\{ip}\lab"], None, listed="name that sing-box gives process 4", ports={"exact": 445})
    case("python", "Python script", sys.executable, lambda ip: [sys.executable, str(LAB / "labpy.py"), ip, "8001-8008"], Path(sys.executable).parent, listed="interpreter", wrong=str(LAB / "labpy.py"))
    run(sys.executable, "-m", "venv", "--without-pip", WORK / "venv")
    inner = WORK / r"venv\Scripts\python.exe"
    case("venv", "Python script in a venv", Path(sys.base_prefix) / "python.exe", lambda ip: [str(inner), str(LAB / "labpy.py"), ip, "8001-8008"], Path(sys.base_prefix), listed="the counter rule names the python.exe of the venv", wrong=str(inner))
    java = Path(os.environ.get("JAVA_HOME_17_X64", "")) / r"bin\java.exe"
    case("java", "Java program", java, lambda ip: [str(java), str(LAB / "LabJava.java"), ip, "8001-8008"], java.parent.parent, listed="the Java runtime")
    if "wsl" not in FAILED:
        case("wsl1", "Program in WSL 1", WORK / r"wsl1\rootfs\labprog", lambda ip: ["wsl.exe", "-d", "lab1", "--exec", "/labprog", ip, "8001-8008"], WORK / "wsl1", listed="file of the Linux system on the Windows disk", wrong=str(SYSTEM / "wsl.exe"),
             seen="(no program)", want={k: False for k in common.PORTS})
        case("wsl2", "Program in WSL 2", SYSTEM / "wsl.exe", lambda ip: ["wsl.exe", "-d", "lab2", "--exec", "/labprog", ip, "8001-8008"], SYSTEM, listed="wsl.exe", seen="(no program)", want={k: False for k in common.PORTS})
    renamed = install("Update App", "Update App.exe")
    waiting = subprocess.Popen([str(renamed), "-stdin"], stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, text=True)
    moved = renamed.with_name("old_Update App.exe")
    case("renamed", "Renamed while running, new file in its place (as Chrome's update does)", renamed, None, renamed.parent, listed="path before the update", seen=str(moved),
         want={"exact": False, "regex": False, "name": False, "old": False})
    ip_renamed = cases[-1]["ip"]
    time.sleep(1)
    os.rename(renamed, moved)
    shutil.copy(WORK / "labprog.exe", renamed)
    case("afterwards", "The same program, started again after the update", renamed, own(renamed), renamed.parent, listed="path on the disk", wrong=str(moved))

    log, socks = str(WORK / "a.log"), OUT / "socks-a.jsonl"
    stress, stop = [], threading.Event()
    if TOGETHER:        # everything at once, as in the run that lost its machine
        six = install("Six App", "Six App.exe")
        case("six", "IPv6 connection", six, None, six.parent, listed="path on the disk")
        cases[-1]["ip"] = common.NET6 + "15"
        starts.append(("six", own(six)(cases[-1]["ip"])))
        stress = common.stress_cases(lambda ident: install("Stress App", f"Stress {ident}.exe"))
        config = common.build_config(cases + stress, ("127.0.0.1", 9250), {"stack": "mixed", "strict_route": False, "route_address": [common.NET + "0/24", common.NET6 + "/32"]}, log)
    else:
        config = four(common.build_config(cases, ("127.0.0.1", 9250), {"stack": "mixed", "strict_route": False, "route_address": [common.NET + "0/24"]}, log))
    fake = subprocess.Popen([sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(socks)], stdout=subprocess.DEVNULL, stderr=open(OUT / "fakesocks.err", "w"))
    core = start_tunnel(config, log, "a", 290 if TOGETHER else 170)
    began, jobs = time.time(), {}
    for ident, command in starts:
        say("starts", ident)
        jobs[ident] = subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=open(WORK / f"out-{ident}.txt", "wb"), stderr=subprocess.STDOUT)
    waiting.stdin.write(f"{ip_renamed} 8001-8008\n")
    waiting.stdin.flush()
    while time.time() - began < 90 and any(job.poll() is None for job in jobs.values()):
        time.sleep(0.5)
    say(f"programs done after {time.time() - began:.0f} s, still running: {[i for i, job in jobs.items() if job.poll() is None]}")
    for job in [*jobs.values(), waiting]:
        if job.poll() is None:
            tree(job.pid)
    if stress:
        common.run_stress(stress, [], None, say)
    stop_tunnel(core)
    fake.kill()
    if stress:
        SECTIONS.append(common.tally(stress, log, socks)[1])
        time.sleep(5)
        stop.set()
    for ident in jobs:
        say(f"output of {ident}:", (WORK / f"out-{ident}.txt").read_bytes().decode(errors="replace").replace("\0", "").strip()[-300:].replace("\r", "").replace("\n", " | "))
    (OUT / "log-a.txt").write_text("".join(common.lab_lines(log, [c["ip"] for c in cases])), encoding="utf-8")
    rows = common.evaluate(cases, log, socks)
    for row in rows:
        if row["expected_seen"] == "(no program)":
            row["path_ok"] = bool(row["seen_paths"]) and all(p.startswith("(no program") for p in row["seen_paths"])
            row["seen_paths"] = sorted({re.sub(r" for [\d.:]+", "", p) for p in row["seen_paths"]})
    (OUT / "result-a.json").write_text(json.dumps(rows, indent=1), encoding="utf-8")
    AGAIN.update(config=config, starts=starts)
    SECTIONS.append(common.table(rows, f"Part A, Windows ({must('cmd.exe', '/c', 'ver')}, sing-box 1.14.9, tunnel for 203.0.113.0/24 only)"))


AGAIN = {}


def again(until_second):
    """Three of 14 machines disappeared in the main part and nowhere else. So: all programs through the tunnel, and the tunnel ended hard, again and again on the same machine."""
    if not AGAIN:
        return
    github = (socket.getaddrinfo("github.com", 443, socket.AF_INET)[0][4][0], 443)
    fake = subprocess.Popen([sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(WORK / "socks-again.jsonl")], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    rounds, back, began = 0, [], time.time()
    while time.time() - START < until_second:
        Path(AGAIN["config"]["log"]["output"]).unlink(missing_ok=True)
        core = start_tunnel(AGAIN["config"], AGAIN["config"]["log"]["output"], "again", 100)
        jobs = [subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) for _, command in AGAIN["starts"]]
        end = time.time() + 32
        while time.time() < end and any(job.poll() is None for job in jobs):
            time.sleep(0.5)
        # every second time the tunnel ends while the programs still have their connections
        if rounds % 2 == 0:
            stop_tunnel(core)
        for job in jobs:
            if job.poll() is None:
                tree(job.pid)
        if rounds % 2:
            stop_tunnel(core)
        stopped = time.time()
        while time.time() - stopped < 60:
            try:
                socket.create_connection(github, 1).close()
                back.append(time.time() - stopped)
                break
            except OSError:
                time.sleep(0.05)
        rounds += 1
        say("again, round", rounds, f"network after {back[-1]:.2f} s" if len(back) == rounds else "NO NETWORK for 60 s")
    fake.kill()
    SECTIONS.append(f"### All programs through the tunnel again and again\n\n{rounds} rounds in {time.time() - began:.0f} s, network back after {len(back)} of {rounds} hard ends"
                    + (f", longest {max(back):.2f} s" if back else "") + ".\n")


def four(config):
    """The same without IPv6 on the adapter."""
    config["inbounds"][0]["address"] = ["172.19.0.1/30"]
    return config


# ------------------------------------------------------------------ two parts that run on machines of their own

def only_some_apps(fake, stop):
    """'Only some apps' as a whole. What really leaves the computer, with and without the rule for datagrams without a program?
    Windows' own packet monitor counts; what the tunnel adapter itself carries (from 172.19.0.1) is taken out."""
    chosen, other = install("Chosen App", "Chosen App.exe"), install("Other App", "Other App.exe")
    udp = str(common.UDP_PORT)
    kinds = [
        ("Chosen program, TCP", chosen, lambda ip: [ip, "8001"], 1, False, False),
        ("Chosen program, 30 UDP sockets that stay open", chosen, lambda ip: ["-udpopen", "udp4", ip, udp, "30"], 1, False, False),
        ("Chosen program, 50 starts, one datagram, ends at once", chosen, lambda ip: ["-udpexit", ip, udp, "0"], 50, None, False),
        ("Chosen program, 50 datagrams, every socket closed at once", chosen, lambda ip: ["-udpclose", ip, udp, "50"], 1, True, False),
        ("Other program, TCP", other, lambda ip: [ip, "8001"], 1, True, True),
        ("Other program, 30 UDP sockets that stay open", other, lambda ip: ["-udpopen", "udp4", ip, udp, "30"], 1, True, True),
        ("Other program, 50 datagrams, every socket closed at once (LIMIT)", other, lambda ip: ["-udpclose", ip, udp, "50"], 1, True, False),
    ]
    folder = [pattern(chosen.parent)]
    run("pktmon", "stop")
    run("pktmon", "filter", "remove")
    say("filter:", run("pktmon", "filter", "add", "lab", "-i", "203.0.113.0/24"))
    say("start:", run("pktmon", "start", "--capture", "--comp", "nics", "--pkt-size", "100", "--file-name", WORK / "wire.etl")[0])
    way = {"type": "socks", "server": "127.0.0.1", "server_port": 9250, "version": "5", "network": "tcp"}
    addresses = {}
    for number, rule in enumerate((False, True)):
        log = str(WORK / f"apps-{number}.log")
        config = {
            "log": {"level": "debug", "output": log, "timestamp": True},
            "dns": {"servers": [{"type": "local", "tag": "network"}]},
            "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30"], "auto_route": True, "strict_route": False, "dns_mode": "disabled", "stack": "mixed", "route_address": [common.NET + "0/24"]}],
            "outbounds": [{**way, "tag": "tor-chosen", "username": "<torS0X>0", "password": "token-of-the-chosen-app"}, {"type": "direct", "tag": "direct"}],
            "route": {"auto_detect_interface": True, "default_domain_resolver": "network", "find_process": True, "final": "direct", "rules": [
                {"process_path_regex": folder, "network": "udp", "action": "reject"},
                {"process_path_regex": folder, "outbound": "tor-chosen"}] + ([
                    {"type": "logical", "mode": "and", "rules": [{"network": "udp"}, {"process_path_regex": ["."], "invert": True}], "action": "reject"}] if rule else [])},
        }
        core = start_tunnel(config, log, "only-some-apps" if rule else "only-some-apps-without-rule", 80)
        jobs = []
        for index, (_, program, arguments, starts, _, _) in enumerate(kinds):
            ip = addresses[index, rule] = common.NET + str(131 + 20 * number + index)
            jobs += [subprocess.Popen([str(program), *arguments(ip)], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) for _ in range(starts)]
        for job in jobs:
            try:
                job.wait(40)
            except subprocess.TimeoutExpired:
                tree(job.pid)
        time.sleep(2)
        stop_tunnel(core)
        time.sleep(2)
    say("stop:", run("pktmon", "stop")[0], "text:", run("pktmon", "etl2txt", WORK / "wire.etl", "--out", WORK / "wire.txt")[0])
    fake.kill()
    stop.set()
    raw = (WORK / "wire.txt").read_bytes()
    text = raw.decode("utf-16" if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else "utf-8", errors="replace")
    wire, inside = {}, {}
    for source, port, target in re.findall(r"(\d+\.\d+\.\d+\.\d+)\.(\d+) > (203\.0\.113\.\d+)\.\d+:", text):
        (inside if source.startswith("172.19.0.") else wire).setdefault(target, set()).add(port)
    (OUT / "wire-sample.txt").write_text("\n".join(re.sub(r"\b(?!203\.0\.113\.|172\.19\.0\.)\d+\.\d+\.\d+\.\d+\.(\d+) >", r"(real adapter).\1 >", line) for line in text.splitlines() if " > 203.0.113." in line)[:6000], encoding="utf-8")
    logins = [json.loads(line) for line in (OUT / "socks-apps.jsonl").read_text().splitlines()]
    lines = ["### Windows, 'only some apps' as a whole: packets on the real adapter (pktmon, counted by source port)", "",
             "Counter test: the same without the last rule. Expected 'something' or 'nothing' on the wire. In brackets: sent into the tunnel.", "",
             "| Case | Without the rule: expected | seen | With the rule: expected | seen | Through Tor with its login | Passed |", "|---|---|---|---|---|---|---|"]
    word = {True: "something", False: "nothing", None: "some, by chance"}
    for index, (title, _, _, _, off, on) in enumerate(kinds):
        seen = [len(wire.get(addresses[index, rule], ())) for rule in (False, True)]
        sent = [len(inside.get(addresses[index, rule], ())) for rule in (False, True)]
        tor = [sum(entry["host"] == addresses[index, rule] and entry["password"] == "token-of-the-chosen-app" for entry in logins) for rule in (False, True)]
        good = off in (None, bool(seen[0])) and bool(seen[1]) == on and all(bool(n) == title.startswith("Chosen program, TCP") for n in tor)
        lines.append(f"| {title} | {word[off]} | {seen[0]} ({sent[0]}) | {word[on]} | {seen[1]} ({sent[1]}) | {tor[0]} and {tor[1]} | {'yes' if good else 'NO'} |")
    SECTIONS.append("\n".join(lines) + "\n")


def loops(part):
    """Which part takes a machine off the network? Runs 3 and 7 lost one each. The same steps again and again, WSL and the tunnel apart and together."""
    stop, rounds = threading.Event(), 0
    if "wsl" in part or "both" in part:
        wsl()
    fake = subprocess.Popen([sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(OUT / "socks-loop.jsonl")], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    program = install("Loop App", "Loop App.exe")
    began = time.time()
    linux = None
    while time.time() - began < 200:
        rounds += 1
        if "wsl" in part or "both" in part:
            run("wsl.exe", "--shutdown", limit=40)
            for version in "12":
                run("wsl.exe", "-d", "lab" + version, "--exec", "/labprog", "-sleep", "1", limit=40)
            if "both" in part:
                linux = subprocess.Popen(["wsl.exe", "-d", "lab2", "--exec", "/labprog", "-sleep", "15"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        if "tunnel" in part or "both" in part:
            for names in (False, True):
                log = str(WORK / f"loop-{rounds}-{names}.log")
                config = four(common.build_config([], ("127.0.0.1", 9250), {"stack": "mixed", "strict_route": False, "route_address": [common.NET + "0/24"]}, log))
                if names:
                    del config["inbounds"][0]["dns_mode"]
                    config["inbounds"][0]["dns_address"] = ["172.19.0.2"]
                    config["route"]["rules"].insert(0, {"port": 53, "action": "hijack-dns"})
                core = start_tunnel(config, log, "loop", 60)
                run(program, common.NET + "9", "8001-8008", limit=30)
                stop_tunnel(core)
        say("round", rounds)
        if linux:
            tree(linux.pid)
    fake.kill()
    stop.set()
    SECTIONS.append(f"### {part}\n\n{rounds} rounds in {time.time() - began:.0f} s, the machine still has its network.\n")


def whole_config(log, strict):
    return {
        "log": {"level": "info", "output": str(log), "timestamp": True},
        "dns": {"servers": [{"type": "local", "tag": "network"}]},
        "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30", "fdfe:dcba:9876::1/126"], "auto_route": True, "strict_route": strict, "stack": "mixed",
                      "route_address": ["0.0.0.0/1", "128.0.0.0/1", "::/1", "8000::/1"]}],
        "outbounds": [{"type": "direct", "tag": "direct"}],
        "route": {"auto_detect_interface": True, "default_domain_resolver": "network", "rules": [{"port": 53, "action": "hijack-dns"}], "final": "direct"},
    }


def power():
    """The machine is restarted hard, as after a power cut, while the whole computer is in the tunnel. lab/reporter/after.js looks at the network afterwards."""
    config = whole_config(WORK / "power.log", True)
    (TRACE / "tunnel.json").write_text(json.dumps(config), encoding="utf-8")
    start_tunnel(config, WORK / "power.log", "power", 300)
    say("routes:", run("route", "print", "-4")[1].count("172.19.0."), "lines with the tunnel; a connection:", socket.create_connection(("github.com", 443), 10).getsockname()[0])
    time.sleep(12)
    run(sys.executable, LAB / "guard.py", "restart")
    time.sleep(600)


def whole(part):
    """The tunnel takes the whole computer, as in the product: started and ended again and again, hard and clean, strict_route on and off.
    How long is the computer without network after each end, and does it ever stay without?"""
    github = (socket.getaddrinfo("github.com", 443, socket.AF_INET)[0][4][0], 443)

    def works(limit=0.7):
        try:
            socket.create_connection(github, limit).close()
            return True
        except OSError:
            return False

    def name_works():
        try:
            socket.getaddrinfo(f"{os.urandom(4).hex()}.github.com", 443)
        except socket.gaierror as error:
            return error.errno in (11001, 11004)
        return True

    def until(test, most=60):
        began = time.time()
        while time.time() - began < most:
            if test():
                return time.time() - began
            time.sleep(0.05)
        return None

    adapters = lambda: run("route", "print", "-4")[1].count("172.19.0.")
    results, began, failed = collections.defaultdict(list), time.time(), []
    while time.time() - began < 420:
        for strict in (True, False):
            for clean in (False, True):
                log = WORK / "whole.log"
                log.unlink(missing_ok=True)
                config = whole_config(log, strict)
                try:
                    core = start_tunnel(config, log, "whole", 60)
                except RuntimeError as error:
                    failed.append(str(error)[-300:])
                    say("did not start:", failed[-1])
                    until(works)
                    continue
                inside = until(works, 20)
                through = github[0] in log.read_text(encoding="utf-8", errors="replace")
                alone = stop_tunnel(core, f"strict_route {strict}", clean)
                results[strict, clean].append({"ended by itself": alone, "while it runs": inside, "through the tunnel": through, "address": until(works), "name": until(name_works), "leftover": adapters()})
        say("round", len(results[True, True]), json.dumps({f"{key}": value[-1] for key, value in results.items()}))
    lines = [f"### {part}: the whole computer in the tunnel, started and ended again and again", "",
             "| strict_route | End | Times | Ended by itself | A connection worked while it ran, and went through the tunnel | Network back after the end: by address, middle and longest | by name, middle and longest | Never back within 60 s | Tunnel addresses left in the routes |", "|---|---|---|---|---|---|---|---|---|"]
    for (strict, clean), rows in results.items():
        spans = {kind: sorted(row[kind] for row in rows if row[kind] is not None) for kind in ("address", "name")}
        text = {kind: f"{values[len(values) // 2]:.2f} s, {values[-1]:.2f} s" if values else "never" for kind, values in spans.items()}
        lines.append(f"| {'on' if strict else 'off'} | {'clean (Ctrl+Break)' if clean else 'hard (TerminateProcess)'} | {len(rows)} | {sum(row['ended by itself'] for row in rows)} | {sum(row['while it runs'] is not None and row['through the tunnel'] for row in rows)} | "
                     f"{text['address']} | {text['name']} | {sum(row['address'] is None or row['name'] is None for row in rows)} | {sum(bool(row['leftover']) for row in rows)} |")
    (OUT / "result-whole.json").write_text(json.dumps({f"strict {k[0]}, clean {k[1]}": v for k, v in results.items()}, indent=1), encoding="utf-8")
    lines += ["", f"Did not start: {len(failed)} times. {' / '.join(sorted(set(failed)))[:600]}"]
    SECTIONS.append("\n".join(lines) + "\n")


def second(part):
    """Second look. The old question for a name took "this name does not exist" as a sign that names work, but Windows may say the same
    when no server answers. Here the name exists (every name below github.io has an address), and the counter test takes the server away."""
    github = (socket.getaddrinfo("github.com", 443, socket.AF_INET)[0][4][0], 443)
    own4, own6, quarters = "198.19.255.1/30", "fdfe:dcba:9876::1/126", ["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2", "::/2", "4000::/2", "8000::/2", "c000::/2"]

    def works():
        try:
            socket.create_connection(github, 0.7).close()
            return True
        except OSError:
            return False

    def ask():
        """(an address came, error number, seconds)"""
        began = time.time()
        try:
            found = socket.getaddrinfo(f"{os.urandom(5).hex()}.github.io", 443, socket.AF_INET)
            return bool(found), 0, round(time.time() - began, 2)
        except socket.gaierror as error:
            return False, error.errno, round(time.time() - began, 2)

    def since(began, test, most=60):
        while time.time() - began < most:
            if test():
                return round(time.time() - began, 2)
            time.sleep(0.03)
        return None

    def shell(text):
        return run("powershell", "-NoProfile", "-Command", text, limit=60)

    lines = [f"### {part}: is there a network after the end of the tunnel? With a question for a name that exists", "", "| Case | Expected | Seen | |", "|---|---|---|---|"]
    plain = [ask() for _ in range(5)]
    lines.append(f"| No tunnel, five new names | an address each time | {plain} | {'yes' if all(a[0] for a in plain) else 'NO'} |")
    code, name = shell("(Add-DnsClientNrptRule -Namespace '.github.io' -NameServers '192.0.2.1' -PassThru).Name; Clear-DnsClientCache")
    dead = [ask() for _ in range(3)]
    say("rule for a dead name server:", code, name[-60:], dead)
    shell(f"Remove-DnsClientNrptRule -Name '{name.split()[-1] if name.split() else ''}' -Force; Clear-DnsClientCache")
    lines.append(f"| COUNTER TEST: the name server for these names is an address where nobody answers | no address | (address, error number, seconds) {dead}. The old test counts 11001 and 11004 as 'names work': **{sum(a[1] in (11001, 11004) for a in dead)} of 3** | {'yes' if not any(a[0] for a in dead) else 'NO'} |")
    again = [ask() for _ in range(3)]
    lines.append(f"| The server is back | an address | {again} | {'yes' if all(a[0] for a in again) else 'NO'} |")

    def setup(kind, log):
        config = whole_config(log, True)
        if kind == "plan":      # adapter, routes and stack as in the shared plan (oneplan.py); everything goes out directly, so that GitHub's own programs keep their connection
            config["inbounds"][0].update(address=[own4, own6], stack="gvisor", route_address=quarters)
        return config

    def left():
        return sum(run("route", "print", family)[1].count(text) for family, text in (("-4", "172.19.0."), ("-4", "198.19.255."), ("-6", "fdfe:dcba:9876")))

    results, began, failed = collections.defaultdict(list), time.time(), []
    while time.time() - began < 660:
        for kind in ("plan", "first"):
            for clean in (False, True):
                log = WORK / "second.log"
                log.unlink(missing_ok=True)
                try:
                    core = start_tunnel(setup(kind, log), log, "second-" + kind, 60)
                except RuntimeError as error:
                    failed.append(str(error)[-300:])
                    since(time.time(), works)
                    continue
                inside, name = works() or works(), ask()
                text = log.read_text(encoding="utf-8", errors="replace")
                stopped, answer = time.time(), {}
                if clean:
                    alone = stop_tunnel(core, kind, True)
                    stopped = time.time()       # a clean end takes its time, the network is asked for from its end on
                else:
                    core.kill()
                    alone = False
                asks = [threading.Thread(target=lambda: answer.update(address=since(stopped, works))), threading.Thread(target=lambda: answer.update(name=since(stopped, lambda: ask()[0])))]
                [t.start() for t in asks]
                [t.join() for t in asks]
                core.wait()
                results[kind, clean].append({**answer, "ended by itself": alone, "inside": inside, "name inside": name[0], "through": github[0] in text, "left": left()})
        say("round", len(results["plan", False]), json.dumps({f"{key}": value[-1] for key, value in results.items()}))
    lines += ["", "| Tunnel | End | Times | While it ran: connection, name, went through the tunnel | Network back: by address, middle and longest | A new name got its address, middle and longest | Never back within 60 s | Own addresses left in the routes |", "|---|---|---|---|---|---|---|---|"]
    for (kind, clean), rows in results.items():
        spans = {key: sorted(row[key] for row in rows if row[key] is not None) for key in ("address", "name")}
        text = {key: f"{values[len(values) // 2]:.2f} s, {values[-1]:.2f} s" if values else "never" for key, values in spans.items()}
        lines.append(f"| {'as in the shared plan: gvisor, quarters, 198.19.255.1/30' if kind == 'plan' else 'as in run 8 to 10: mixed, halves, 172.19.0.1/30'}, strict_route on | {'clean (Ctrl+Break)' if clean else 'hard (TerminateProcess)'} | {len(rows)} | "
                     f"{sum(row['inside'] for row in rows)}, {sum(row['name inside'] for row in rows)}, {sum(row['through'] for row in rows)} | {text['address']} | {text['name']} | {sum(row['address'] is None or row['name'] is None for row in rows)} | {sum(bool(row['left']) for row in rows)} |")
    (OUT / "result-second.json").write_text(json.dumps({f"{k[0]}, clean {k[1]}": v for k, v in results.items()}, indent=1), encoding="utf-8")
    lines += ["", f"Did not start: {len(failed)} times. {' / '.join(sorted(set(failed)))[:600]}"]
    SECTIONS.append("\n".join(lines) + "\n")


def third(part):
    """Second look, 'only some apps' with the adapter, the stack and the routes of the shared plan: sockets of a chosen program that are tied to the
    computer's own address, as a browser does it in a video call. Then the same with a rule of the Windows firewall that closes every
    other adapter for the chosen programs."""
    import rtc
    found = OUT.parent / "rtc.jsonl"        # holds addresses of the machine, stays outside of 'out'
    rtc.serve(9300, str(found), True)
    fake = subprocess.Popen([sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(OUT / "socks-third.jsonl")], stdout=subprocess.DEVNULL, stderr=open(OUT / "fakesocks.err", "w"))
    chosen, other, chrome, fox = install("Chosen App", "Chosen App.exe"), install("Other App", "Other App.exe"), app_path("chrome.exe"), app_path("firefox.exe")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
        probe.connect(("8.8.8.8", 53))
        own = probe.getsockname()[0]

    def shell(text):
        return run("powershell", "-NoProfile", "-Command", text, limit=90)
    card = shell(f"(Get-NetIPAddress -IPAddress {own}).InterfaceAlias")[1].strip()
    say("firewall:", shell("Get-NetFirewallProfile | ForEach-Object { $_.Name + ' ' + $_.Enabled + ' ' + $_.DefaultOutboundAction }")[1].replace("\n", ", "), "card:", card)

    def program(path, *arguments):
        try:
            return subprocess.run([str(path), *map(str, arguments)], stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=40, check=False).stdout.replace("\n", " ")[-90:]
        except subprocess.TimeoutExpired:
            return "took too long"

    def video(browser, case, target, perm):
        """The page reports after 8 seconds. No option --timeout: with it Chrome ends before that (run 2 of the second look)."""
        (WORK / case).mkdir()
        (WORK / case / "user.js").write_text(rtc.FIREFOX)
        command = ["-headless", "-wait-for-browser", "-no-remote", "-profile", str(WORK / case)] if browser == fox else [
            "--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir={WORK / case}", "--use-fake-ui-for-media-stream", "--use-fake-device-for-media-stream"]
        job = subprocess.Popen([browser, *command, f"http://127.0.0.1:9300/rtc?perm={perm}&stun={target}:3478&case={case}"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        until = time.time() + 40
        while time.time() < until and "did not report" in rtc.result(str(found), case, own):
            time.sleep(0.5)
        tree(job.pid)
        return rtc.result(str(found), case, own)
    kinds = [
        ("Chosen program, TCP, not tied", lambda ip, n: program(chosen, ip, "8001"), False),
        ("Chosen program, 50 UDP sockets, not tied", lambda ip, n: program(chosen, "-udpports", "udp4", ip, 7002, 30000 + 100 * n, 50, 100, "a"), False),
        ("Chosen program, 50 UDP sockets tied to the computer's address", lambda ip, n: program(chosen, "-bound", own, ip, 7002, 50, "b"), True),
        ("Chosen program, 3 TCP connections tied to the computer's address", lambda ip, n: program(chosen, "-boundtcp", own, ip, 8001, 3), True),
        ("Chrome as chosen program, page with WebRTC, no microphone allowed", lambda ip, n: video(chrome, f"n{n}", ip, 0), None),
        ("Chrome as chosen program, page with WebRTC, microphone allowed, as in a video call", lambda ip, n: video(chrome, f"y{n}", ip, 1), None),
        ("Firefox as chosen program, page with WebRTC, no microphone allowed", lambda ip, n: video(fox, f"fn{n}", ip, 0), None),
        ("Firefox as chosen program, page with WebRTC, microphone allowed", lambda ip, n: video(fox, f"fy{n}", ip, 1), None),
        ("COUNTER TEST: other program, 50 UDP sockets tied to the address", lambda ip, n: program(other, "-bound", own, ip, 7002, 50, "c"), "both"),
        ("COUNTER TEST: other program, 50 UDP sockets, not tied", lambda ip, n: program(other, "-udpports", "udp4", ip, 7002, 40000 + 100 * n, 50, 100, "d"), "both")]
    folders = [pattern(chosen.parent), pattern(Path(chrome).parent), pattern(Path(fox).parent)]
    log = WORK / "third.log"
    config = whole_config(log, True)
    config["log"]["level"] = "debug"
    config["inbounds"][0].update(address=["198.19.255.1/30", "fdfe:dcba:9876::1/126"], stack="gvisor", route_address=["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2", "::/2", "4000::/2", "8000::/2", "c000::/2"])
    config["outbounds"].append({"type": "socks", "tag": "tor-chosen", "server": "127.0.0.1", "server_port": 9250, "version": "5", "network": "tcp", "username": "<torS0X>0", "password": "token-of-the-chosen-app"})
    config["route"].update(find_process=True, rules=[{"port": 53, "action": "hijack-dns"}, {"process_path_regex": folders, "network": "udp", "action": "reject"}, {"process_path_regex": folders, "outbound": "tor-chosen"},
                                                     {"type": "logical", "mode": "and", "rules": [{"network": "udp"}, {"process_path_regex": ["."], "invert": True}], "action": "reject"}])
    run("pktmon", "stop")
    run("pktmon", "filter", "remove")
    say("filter:", run("pktmon", "filter", "add", "lab", "-i", "203.0.113.0/24"))
    say("start:", run("pktmon", "start", "--capture", "--comp", "nics", "--pkt-size", "100", "--file-name", WORK / "wire.etl")[0])
    core = start_tunnel(config, log, "third", 700)
    said, text = {}, ""
    try:
        for n in (0, 1):
            if n:
                quote = lambda path: "'" + str(path).replace("'", "''") + "'"
                say("firewall rules:", shell(f"foreach ($p in {quote(chosen)}, {quote(chrome)}, {quote(fox)}) {{ New-NetFirewallRule -DisplayName 'lab third' -Direction Outbound -Action Block -Program $p -InterfaceAlias {quote(card)} | Out-Null }}; "
                                            "Set-NetFirewallProfile -All -Enabled True -DefaultOutboundAction Allow; (Get-NetFirewallRule -DisplayName 'lab third').Count"))
                time.sleep(2)
            for k, (title, job, _) in enumerate(kinds):
                said[n, k] = job(common.NET + str(131 + 20 * n + k), n)
                say(n, title, said[n, k])
        time.sleep(2)
    finally:
        shell("Remove-NetFirewallRule -DisplayName 'lab third'")
        stop_tunnel(core)
        text = log.read_text(encoding="utf-8", errors="replace")
    say("stop:", run("pktmon", "stop")[0], "text:", run("pktmon", "etl2txt", WORK / "wire.etl", "--out", WORK / "wire.txt")[0])
    fake.kill()
    raw = (WORK / "wire.txt").read_bytes()
    packets = raw.decode("utf-16" if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else "utf-8", errors="replace")
    wire, inside = collections.defaultdict(set), collections.defaultdict(set)
    for source, port, target in re.findall(r"(\d+\.\d+\.\d+\.\d+)\.(\d+) > (203\.0\.113\.\d+)\.\d+:", packets):
        (inside if source.startswith("198.19.255.") else wire)[target].add(port)
    path = OUT / "socks-third.jsonl"
    logins = [json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []
    lines = [f"### {part}: Windows, 'only some apps' with the shared plan's tunnel (gvisor, quarters, strict_route on), sockets tied to the computer's address", "",
             "Outside: source ports seen by Windows' packet monitor that did not come from the tunnel's address. In brackets: ports seen inside the tunnel.", "",
             "| Case | Outside, only the tunnel | Outside, with the firewall rules | Reached Tor's port with its login | The program said | |", "|---|---|---|---|---|---|"]
    for k, (title, _, leaks) in enumerate(kinds):
        ips = [common.NET + str(131 + 20 * n + k) for n in (0, 1)]
        seen, sent = [len(wire[ip]) for ip in ips], [len(inside[ip]) for ip in ips]
        tor = [sum(entry["host"] == ip and entry["password"] == "token-of-the-chosen-app" for entry in logins) for ip in ips]
        good = seen[0] > 0 and seen[1] > 0 if leaks == "both" else seen[1] == 0 and (seen[0] == 0 if leaks is False else True)
        lines.append(f"| {title} | {seen[0]} ({sent[0]}) | {seen[1]} ({sent[1]}) | {tor[0]} and {tor[1]} | {said.get((0, k))} / {said.get((1, k))} | {'yes' if good else 'NO'} |")
    lines += ["", f"sing-box judged {text.count('router: found process path')} connections in all."]
    SECTIONS.append("\n".join(lines) + "\n")


def alone(part):
    """IPv6 (six) or many connections (stress), each with the tunnel on a machine of its own: run 3 lost the machine there."""
    log, socks = str(WORK / f"{part}.log"), OUT / f"socks-{part}.jsonl"
    fake = subprocess.Popen([sys.executable, str(LAB / "common.py"), "fakesocks", "127.0.0.1", "9250", str(socks)], stdout=subprocess.DEVNULL, stderr=open(OUT / "fakesocks.err", "w"))
    stop = threading.Event()
    if part == "apps":
        return only_some_apps(fake, stop)
    if part == "six":
        cases = []
        for ident, title, ip in (("six", "IPv6 connection", common.NET6 + "15"), ("both", "IPv4 connection beside it", common.NET + "16")):
            path = install("Six App", f"Six {ident}.exe")
            cases.append({"id": ident, "title": title, "ip": ip, "path": str(path), "folder": pattern(path.parent), "wrong": r"C:\Windows\explorer.exe", "listed": "path on the disk"})
        config = common.build_config(cases, ("127.0.0.1", 9250), {"stack": "mixed", "strict_route": False, "route_address": [common.NET + "0/24", common.NET6 + "/32"]}, log)
        core = start_tunnel(config, log, part, 40)
        say("adapters:", run("powershell", "-NoProfile", "-Command", "Get-NetIPInterface | Format-Table -HideTableHeaders ifIndex,InterfaceAlias,AddressFamily,InterfaceMetric,ConnectionState | Out-String -Width 120", limit=30)[1])
        jobs = [subprocess.Popen([c["path"], c["ip"], "8001-8008"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) for c in cases]
        for job in jobs:
            try:
                job.wait(20)
            except subprocess.TimeoutExpired:
                tree(job.pid)
        stop_tunnel(core)
        rows = common.evaluate(cases, log, socks)
        (OUT / "result-six.json").write_text(json.dumps(rows, indent=1), encoding="utf-8")
        (OUT / "log-six.txt").write_text("".join(common.lab_lines(log, [c["ip"] for c in cases])), encoding="utf-8")
        SECTIONS.append(common.table(rows, "Windows, IPv6 in the tunnel"))
    else:
        cases = common.stress_cases(lambda ident: install("Stress App", f"Stress {ident}.exe"))
        config = four(common.build_config(cases, ("127.0.0.1", 9250), {"stack": "mixed", "strict_route": False, "route_address": [common.NET + "0/24"]}, log))
        core = start_tunnel(config, log, part, 420)
        common.run_stress(cases, [], None, say)
        stop_tunnel(core)
        numbers, text = common.tally(cases, log, socks)
        (OUT / "result-stress.json").write_text(json.dumps(numbers, indent=1), encoding="utf-8")
        (OUT / "log-stress.txt").write_text("".join(common.lab_lines(log, [c["ip"] for c in cases], 60000)[-3000:]), encoding="utf-8")
        SECTIONS.append(text)
    time.sleep(5)
    stop.set()
    fake.kill()


# ------------------------------------------------------------------ part B

def start_tor():
    folder, data = WORK / "tor", WORK / "tor-data"
    data.mkdir()
    (WORK / "torrc").write_text(f"""DataDirectory {data}
SocksPort 127.0.0.1:9150
SocksPort 127.0.0.1:9152 NoIsolateSOCKSAuth
SocksPort 127.0.0.1:9153 KeepAliveIsolateSOCKSAuth
ControlPort 127.0.0.1:9151
CookieAuthentication 1
GeoIPFile {folder}\\data\\geoip
GeoIPv6File {folder}\\data\\geoip6
ConfluxEnabled 0
""")
    return subprocess.Popen([folder / r"tor\tor.exe", "-f", WORK / "torrc"], stdout=open(WORK / "tor.log", "w"), stderr=subprocess.STDOUT)


def torlab(mode, heading, out, limit, **more):
    options = {"control": 9151, "cookie": str(WORK / r"tor-data\control_auth_cookie"), "host": "127.0.0.1", "socks": 9150, "plain": 9152, "keep": 9153, "steps": ["again", "plain", "close", "renew", "forms"],
               "heading": heading, "out": str(OUT / out), **more}
    path = WORK / f"{out}.options.json"
    path.write_text(json.dumps(options))
    try:
        subprocess.run([sys.executable, str(LAB / "torlab.py"), mode, str(path)], timeout=limit, check=False, stdout=open(OUT / f"{out}.log", "w"), stderr=subprocess.STDOUT)
    except subprocess.TimeoutExpired:
        say(out, "took too long")
    done = OUT / f"{out}.md"
    return done.read_text(encoding="utf-8") if done.exists() else f"### {heading}\n\nNo result, see {out}.log.\n"


def end_to_end():
    site, url = "check.torproject.org", "https://check.torproject.org/api/ip"
    program = install("Own Way App", "Own Way App.exe")
    apps = [{"id": "chrome", "path": app_path("chrome.exe"), "args": ["--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir={WORK}\\way-chrome", "--timeout=60000", "--dump-dom", url]},
            {"id": "edge", "path": app_path("msedge.exe"), "args": ["--headless=new", "--no-first-run", "--disable-gpu", f"--user-data-dir={WORK}\\way-edge", "--timeout=60000", "--dump-dom", url]},
            {"id": "firefox", "path": app_path("firefox.exe"), "args": ["-headless", "-no-remote", "-profile", str(WORK / "ff-way"), "-screenshot", str(WORK / "ff-way.png"), url]},
            {"id": "own", "path": str(program), "args": ["-get", url]}]
    (WORK / "ff-way").mkdir()
    for app in apps:
        app["token"] = os.urandom(12).hex()
    log = str(WORK / "b.log")
    way = {"type": "socks", "server": "127.0.0.1", "server_port": 9150, "version": "5", "network": "tcp"}
    config = {
        "log": {"level": "debug", "output": log, "timestamp": True},
        "dns": {"servers": [{"type": "fakeip", "tag": "fake", "inet4_range": "198.18.0.0/15"}, {"type": "local", "tag": "network"}],
                "rules": [{"domain": [site], "query_type": ["A"], "server": "fake"}, {"domain": [site], "action": "predefined"}], "final": "network"},
        "inbounds": [{"type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30"], "auto_route": True, "strict_route": False, "stack": "mixed",
                      "dns_address": ["172.19.0.2"], "route_address": ["198.18.0.0/15"]}],
        "outbounds": [{"type": "direct", "tag": "direct"}, {**way, "tag": "tor"}] + [{**way, "tag": "tor-" + a["id"], "username": "<torS0X>0", "password": a["token"]} for a in apps],
        "route": {"auto_detect_interface": True, "default_domain_resolver": "network", "find_process": True,
                  "rules": [{"port": 53, "action": "hijack-dns"}] + [rule for a in apps for rule in (
                      {"process_path": [a["path"]], "ip_cidr": ["198.18.0.0/15"], "network": "udp", "action": "reject"}, {"process_path": [a["path"]], "domain": [site], "outbound": "tor-" + a["id"]})]
                  + [{"domain": [site], "outbound": "tor"}],
                  "final": "direct"},
    }
    core = start_tunnel(config, log, "e2e", 200)
    during = run("powershell", "-NoProfile", "-Command", "(Resolve-DnsName github.com -Type A).IPAddress; '--'; (Resolve-DnsName check.torproject.org -Type A).IPAddress", limit=40)[1].split("--")
    run("nslookup.exe", site, "172.19.0.2", limit=20)
    text = torlab("apps", "Part B, Windows: four programs through the tunnel to the same Tor", "result-b-e2e", 150,
                  plan={"apps": apps, "prefix": [], "kill": ["taskkill", "/F", "/T", "/PID"], "limit": 70, "pages": False})
    stop_tunnel(core)
    asked = collections.Counter((common.base(c["path"]) if c["path"] else "(no program)") for c in common.read_log(log).values() if any("hijack-dns" in m for m in c["match"]))
    text += f"\nPrograms that sent the name questions into the tunnel: {dict(asked)}\n\nWhile the tunnel was up: github.com got {'a real' if during[0].strip() and '198.18.' not in during[0] else 'NO real'} address, "
    text += f"check.torproject.org got {'a fake' if '198.18.' in during[-1] else 'NO fake'} one.\n"
    ways = [re.sub(r"^\S+ \S+ \S+ ", "", line) for line in Path(log).read_text(encoding="utf-8", errors="replace").splitlines()
            if "outbound/socks" in line or re.search(r"process path: .*\\(chrome|msedge|firefox|Own Way App|nslookup|svchost)\.exe", line)]
    (OUT / "log-e2e.txt").write_text("\n".join(ways[:400]), encoding="utf-8")
    SECTIONS.append(text)


def write_result():
    (OUT / "result.md").write_text("# E5, Windows job\n\n" + "\n\n".join(SECTIONS), encoding="utf-8")


def main():
    WORK.mkdir()
    part = re.sub(r"-\d+$", "", os.environ.get("LAB_PART", "main"))
    if part not in ("second", "third"):
        subprocess.Popen([sys.executable, str(LAB / "guard.py")], creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP, close_fds=True)
    if part == "restart":
        time.sleep(45)
        run(sys.executable, LAB / "guard.py", "restart")
        time.sleep(600)
    if part == "power":
        get_singbox()
        power()
    if part not in ("main", "together", "prep"):
        jobs = [threading.Thread(target=guarded, args=(name, job)) for name, job in (("singbox", get_singbox), ("program", lambda: build("windows", WORK / "labprog.exe")))]
        [t.start() for t in jobs]
        [t.join() for t in jobs]
        if "loop" in part and "whole" not in part:
            build("linux", WORK / "labprog-linux")
        try:
            (second if part == "second" else third if part == "third" else whole if "whole" in part else loops if "loop" in part else alone)(part)
        except Exception:
            traceback.print_exc()
            SECTIONS.append(f"Part {part} stopped: " + traceback.format_exc()[-800:])
            run("taskkill", "/F", "/IM", "sing-box.exe")
        write_result()
        return say("all done")
    jobs = {name: threading.Thread(target=guarded, args=(name, job), daemon=True) for name, job in (("tor", get_tor), ("singbox", get_singbox), ("programs", programs))}
    [t.start() for t in jobs.values()]
    jobs["tor"].join(250)
    tor, answer = None, {}
    if "tor" not in FAILED:
        say("tor starts")
        tor = start_tor()
        part_b = threading.Thread(target=lambda: answer.update(text=torlab("main", "Part B, Windows: one Tor with ConfluxEnabled 0, many logins", "result-b", 420)), daemon=True)
        part_b.start()
    jobs["singbox"].join(200)
    jobs["programs"].join(420)
    if part == "prep":
        say("prepared, failed:", FAILED)
        time.sleep(20)
        if tor:
            tor.kill()
        SECTIONS.append("Prepared.\n")
        write_result()
        return say("all done")
    if FAILED:
        SECTIONS.append("Preparation failed: " + json.dumps(FAILED) + "\n")
    try:
        part_a()
    except Exception:
        traceback.print_exc()
        SECTIONS.append("Part A stopped: " + traceback.format_exc()[-800:])
        run("taskkill", "/F", "/IM", "sing-box.exe")
    write_result()
    if tor:
        part_b.join(430)
        SECTIONS.append(answer.get("text", "Part B did not end in time."))
        write_result()
        try:
            end_to_end()
        except Exception:
            traceback.print_exc()
            SECTIONS.append("End to end stopped: " + traceback.format_exc()[-800:])
            run("taskkill", "/F", "/IM", "sing-box.exe")
        tor.kill()
    write_result()
    try:
        again(930)
    except Exception:
        traceback.print_exc()
        SECTIONS.append("The rounds stopped: " + traceback.format_exc()[-800:])
        run("taskkill", "/F", "/IM", "sing-box.exe")
    write_result()
    say("all done")


try:
    main()
finally:
    if TRACE.exists():
        (TRACE / "done").write_text("done")
