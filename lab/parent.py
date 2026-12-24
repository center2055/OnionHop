"""A stand-in for OnionHop in the ownership cases: starts Tor, then waits to be killed.
Usage: parent.py <job.json>. The answer file gets the process number of Tor."""
import ctypes
import json
import os
import re
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from torlab import Control, WIN, hash_password  # noqa: E402


def kill_on_close_job(proc):
    """Windows: a job object that ends everything in it when its last handle (ours) is closed. 3.13 does the same."""
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.CreateJobObjectW.restype = ctypes.c_void_p
    k.CreateJobObjectW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p]
    k.SetInformationJobObject.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p, ctypes.c_uint32]
    k.AssignProcessToJobObject.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    job = k.CreateJobObjectW(None, None)
    info = (ctypes.c_byte * 144)()                      # JOBOBJECT_EXTENDED_LIMIT_INFORMATION on 64 bit
    ctypes.c_uint32.from_buffer(info, 16).value = 0x2000  # LimitFlags = KILL_ON_JOB_CLOSE
    ok1 = k.SetInformationJobObject(job, 9, ctypes.byref(info), 144)
    ok2 = k.AssignProcessToJobObject(job, int(proc._handle))
    return bool(ok1 and ok2), job


def main():
    job = json.load(open(sys.argv[1], encoding="utf-8"))
    password = "pw-" + os.urandom(12).hex()
    lines = ["DisableNetwork 1", "SocksPort 127.0.0.1:auto", "ControlPort 127.0.0.1:auto", "HashedControlPassword " + hash_password(password),
             "Log notice stdout", *job["lines"]]
    if job["owner_pid"]:
        lines.insert(0, f"__OwningControllerProcess {os.getpid()}")
    env = dict(os.environ)
    if not WIN:
        env["LD_LIBRARY_PATH"] = job["tor_dir"]
    p = subprocess.Popen([job["tor"], "-f", "-", "--defaults-torrc", "none"], cwd=job["tor_dir"], env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    answer = {"pid": p.pid, "parent": os.getpid()}
    if job["job_object"]:
        answer["job"], keep = kill_on_close_job(p)
    p.stdin.write(("\n".join(lines) + "\n").encode("mbcs" if WIN else "utf-8"))
    p.stdin.close()
    ctl = None
    for raw in p.stdout:
        m = re.search(rb"Opened Control listener connection \(ready\) on 127\.0\.0\.1:(\d+)", raw)
        if m:
            ctl = Control(int(m.group(1)))
            break
    answer["login"] = ctl.cmd(f'AUTHENTICATE "{password}"', 90)[0] if ctl else "no control port"
    if ctl and job["take_ownership"]:
        answer["take"] = ctl.cmd("TAKEOWNERSHIP")[0]
    if ctl:
        ctl.cmd("SETEVENTS TRANSPORT_LAUNCHED")
        ctl.cmd("SETCONF DisableNetwork=0")
        answer["transport"] = ctl.wait_event(lambda x: x.startswith("TRANSPORT_LAUNCHED"), 20) is not None
    with open(job["answer"] + ".new", "w", encoding="utf-8") as f:
        json.dump(answer, f)
    os.replace(job["answer"] + ".new", job["answer"])
    if job["close_control"] and ctl:
        ctl.close()
    for raw in p.stdout:          # keep reading, so that Tor never waits for us
        pass
    time.sleep(600)


main()
