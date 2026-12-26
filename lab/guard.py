"""Experiment E5: watches the network of a throwaway Windows machine of GitHub from a process of its own, once a second.

It writes to C:\\e5r\\trace\\guard.txt, every line straight to the disk. If the network is gone it takes away one thing
after the other and writes down which one helped. The last way is a hard restart: a task of Windows then sends the trace."""
import ctypes
import os
import socket
import subprocess
import sys
import time
from ctypes import wintypes
from pathlib import Path

if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit(0)
TRACE, DONE, START = Path(r"C:\e5r\trace\guard.txt"), Path(r"C:\e5r\done"), time.time()
AZURE = ("168.63.129.16", 80)       # the computer that Azure gives every machine as its neighbour


def note(*words):
    with open(TRACE, "a", encoding="utf-8") as file:
        file.write(time.strftime("%H:%M:%S", time.gmtime()) + f" {time.time() - START:7.1f} " + " ".join(map(str, words)) + "\n")
        file.flush()
        os.fsync(file.fileno())


def run(*command, limit=40):
    try:
        done = subprocess.run(command, capture_output=True, timeout=limit, check=False, stdin=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
        return f"{done.returncode} " + (done.stdout + done.stderr).decode(errors="replace").strip()
    except subprocess.TimeoutExpired:
        return "took too long"


def reach(target, limit=2.0):
    try:
        socket.create_connection(target, limit).close()
        return "yes"
    except OSError as error:
        return type(error).__name__ + (f" {error.winerror}" if getattr(error, "winerror", None) else "")


def names():
    try:
        socket.getaddrinfo(f"{os.urandom(3).hex()}.github.com", 443)
        return "yes"
    except socket.gaierror as error:
        return "yes" if error.errno in (11001, 11004) else str(error.errno)


def load(before=[0, 0]):
    """Processor and memory in percent."""
    idle, kernel, user = wintypes.FILETIME(), wintypes.FILETIME(), wintypes.FILETIME()
    ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user))
    free, whole = (sum((t.dwHighDateTime << 32) + t.dwLowDateTime for t in times) for times in ((idle,), (kernel, user)))
    busy = 100 - 100 * (free - before[0]) / max(1, whole - before[1])
    before[:] = [free, whole]

    class Memory(ctypes.Structure):
        _fields_ = [("length", wintypes.DWORD), ("load", wintypes.DWORD)] + [(name, ctypes.c_ulonglong) for name in "abcdefg"]
    memory = Memory(length=ctypes.sizeof(Memory))
    ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(memory))
    return f"processor {busy:.0f} %, memory {memory.load} %"


def hard_restart():
    """Restarts at once, without asking or telling any program."""
    handle, luid = wintypes.HANDLE(), ctypes.c_longlong()
    kernel, advapi = ctypes.WinDLL("kernel32"), ctypes.WinDLL("advapi32")
    kernel.GetCurrentProcess.restype = wintypes.HANDLE
    advapi.OpenProcessToken.argtypes = [wintypes.HANDLE, wintypes.DWORD, ctypes.POINTER(wintypes.HANDLE)]
    advapi.OpenProcessToken(kernel.GetCurrentProcess(), 0x28, ctypes.byref(handle))
    advapi.LookupPrivilegeValueW(None, "SeShutdownPrivilege", ctypes.byref(luid))

    class Privileges(ctypes.Structure):
        _pack_ = 4
        _fields_ = [("count", wintypes.DWORD), ("luid", ctypes.c_longlong), ("attributes", wintypes.DWORD)]
    wanted = Privileges(1, luid.value, 2)
    advapi.AdjustTokenPrivileges.argtypes = [wintypes.HANDLE, wintypes.BOOL, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p, ctypes.c_void_p]
    advapi.AdjustTokenPrivileges(handle, False, ctypes.byref(wanted), 0, None, None)
    time.sleep(1)
    ctypes.WinDLL("ntdll").NtShutdownSystem(1)


def state():
    note("routes:", run("route", "print", "-4"))
    note("adapters:", run("powershell", "-NoProfile", "-Command", "Get-NetAdapter -IncludeHidden | Where-Object Status -ne 'Not Present' | Format-Table -AutoSize Name,InterfaceDescription,ifIndex,Status | Out-String -Width 160; "
                          "Get-NetIPAddress -AddressFamily IPv4 | Format-Table -AutoSize InterfaceAlias,IPAddress,AddressState | Out-String -Width 160; Get-VMSwitch -ErrorAction SilentlyContinue | Out-String"))


def main():
    github = (socket.getaddrinfo("github.com", 443, socket.AF_INET)[0][4][0], 443)
    ways = [
        ("tunnel program ended", lambda: run("taskkill", "/F", "/IM", "sing-box.exe")),
        ("address asked for again", lambda: run("ipconfig", "/renew")),
        ("WSL ended", lambda: run("wsl.exe", "--shutdown")),
        ("network adapter switched off and on", lambda: run("powershell", "-NoProfile", "-Command", "Get-NetAdapter -Physical | Restart-NetAdapter -Confirm:$false")),
    ]
    last, lost, told = None, 0, 0.0
    load()
    while not DONE.exists():
        began = time.time()
        now = (reach(github), reach(AZURE, 1.0), names())
        if now != last or time.time() - told > 10:
            note("github", now[0], "| neighbour", now[1], "| names", now[2], "|", load())
            last, told = now, time.time()
        lost = 0 if now[0] == "yes" else lost + 1
        if lost == 8:
            note("NO NETWORK")
            state()
            for title, way in ways:
                note(title + ":", way()[:300])
                back = time.time()
                while time.time() - back < 25 and reach(github) != "yes":
                    time.sleep(0.5)
                if reach(github) == "yes":
                    note(f"THE NETWORK IS BACK {time.time() - back:.1f} s after: {title}")
                    lost = 0
                    break
            else:
                state()
                note("nothing helped, restarting the machine")
                hard_restart()
        time.sleep(max(0.0, 1 - (time.time() - began)))
    note("done")


if __name__ == "__main__":
    if sys.argv[1:] == ["restart"]:
        note("a restart on purpose, to see that the report after a restart works")
        hard_restart()
    else:
        try:
            main()
        except Exception as problem:
            note("the guard stopped:", type(problem).__name__, problem)
            raise
