"""Experiment E2 on Linux: all machines at the same time, then one table."""
import json, os, sys, threading
import way, units, boxes
from lib import *

out = sys.argv[1]
only = set(sys.argv[2:])
way.OUTDIR = out
sh("modprobe ip_tables; modprobe ip6_tables; modprobe iptable_filter; modprobe ip6table_filter; modprobe br_netfilter 2>/dev/null; true")
sh(f"ip link add marker0 type dummy; ip addr add {MARK4}/32 dev marker0; ip -6 addr add {MARK6}/128 dev marker0 nodad; ip addr add {BEHIND}/32 dev marker0; ip link set marker0 up; "
   "sysctl -qw net.ipv4.ip_forward=1; "
   "iptables -I FORWARD 1 -s 10.77.0.0/16 -j ACCEPT; iptables -I FORWARD 1 -d 10.77.0.0/16 -j ACCEPT; "
   "iptables -t nat -A POSTROUTING -s 10.77.0.0/16 ! -d 10.77.0.0/16 -j MASQUERADE")
bg(["python3", f"{HERE}/services.py", f"{W}/sink.log"], f"{W}/services.log")

jobs = [
    ("m1", way.run, 1, "direct", "nft", False, False, True),
    ("m2", way.run, 2, "obfs4", "nft", False, False, True),
    ("m3", way.run, 3, "webtunnel", "nft", False, False, True, False),
    ("m4", way.run, 4, "snowflake", "nft", False, False, True),
    ("m5", way.run, 5, "webtunnel", "iptables", True, False, True),
    ("m6", way.run, 6, "snowflake", "iptables-legacy", True, False, True, False),
    ("m7", way.run, 7, "obfs4", "iptables", False, False, True),
    ("m12", way.run, 12, "snowflake", "nft", True, True),
    ("m8", way.control, 8),
    ("m9", units.run, 9),
    ("m10", boxes.docker_case, 10),
    ("m11", boxes.vm_case, 11),
    ("distros", boxes.distros),
    # second wave, after the ways: here the load of the machine is the question
    ("w1", way.storm, 21, "quiet"),
    ("w2", way.storm, 22, "early"),
    ("w3", way.storm, 23, "late"),
    ("w4", way.storm, 24, "uid"),
]
for j in jobs:
    if len(j) > 2:
        sh(["useradd", "--no-create-home", "--shell", "/bin/bash", f"labu{j[2]}"])


def write():
    with rows_lock:
        r = list(rows)
    json.dump(r, open(f"{out}/result.json", "w"), indent=1)
    bad = [x for x in r if not x["ok"]]
    with open(f"{out}/result.md", "w") as f:
        f.write(f"# E2 on Linux\n\n{len(r)} rows, {len(bad)} not as expected, {time.time() - START:.0f} s, kernel {os.uname().release}, "
                f"{sh('nft --version').stdout.strip()}, {sh('iptables --version').stdout.strip()}\n\n")
        cell = lambda s: str(s).replace("|", "\\|").replace("\n", " ")
        if bad:
            f.write("## Not as expected\n\n| Where | Case | Expected | Seen |\n|---|---|---|---|\n")
            f.writelines(f"| {cell(x['group'])} | {cell(x['case'])} | {cell(x['expect'])} | {cell(x['seen'])} |\n" for x in bad)
        for g in dict.fromkeys(x["group"] for x in r):
            f.write(f"\n## {g}\n\n| Case | Expected | Seen | Kind | As expected |\n|---|---|---|---|---|\n")
            f.writelines(f"| {cell(x['case'])} | {cell(x['expect'])} | {cell(x['seen'])} | {x['kind']} | {'yes' if x['ok'] else 'NO'} |\n"
                         for x in r if x["group"] == g)


threads = []
end = START + 1200
for wave in (False, True):
    for j in jobs:
        if j[0].startswith("w") != wave or only and j[0] not in only:
            continue
        t = threading.Thread(target=boxes.guarded, args=(j[0], *j[1:]), daemon=True)
        t.start()
        threads.append((j[0], t))
    while any(t.is_alive() for _, t in threads) and time.time() < end:
        time.sleep(2)
        write()
for name, t in threads:
    if t.is_alive():
        row(name, "ends in time", "yes", "still running after 20 minutes", False, "broken")
write()
NAMES = ["name.from.the.bridge.line"]
for d in ("nft-block.nft", "iptables-block.txt", "ip6tables-block.txt", "iptables-release.txt", "sing-box.json", "sing-box-snowflake.json", "sing-box-own-user.json"):
    text = {"nft-block.nft": nft_block(), "iptables-block.txt": ipt_block(), "ip6tables-block.txt": ipt_block(True),
            "iptables-release.txt": ipt_release(), "sing-box.json": json.dumps(singbox(names=NAMES), indent=1),
            "sing-box-snowflake.json": json.dumps(singbox(how="tcp+udp", names=NAMES), indent=1),
            "sing-box-own-user.json": json.dumps(singbox(how="uid", engine=(), names=NAMES), indent=1)}[d]
    open(f"{out}/{d}", "w").write(text)
for p in children:
    try:
        os.killpg(p.pid, 9)
    except OSError:
        pass
os._exit(0)
