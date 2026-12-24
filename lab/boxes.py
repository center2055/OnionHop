"""Containers and virtual machines beside the block, and the rule sets on other distributions."""
import json, os, re, signal, subprocess, threading, time
import way
from lib import *


# ---------------------------------------------------------------- Docker in the same network as the block
def docker_case(n):
    g = "Docker beside it"
    m = Machine(n, "docker")
    m.up()
    m.bg(["python3", f"{HERE}/fakesocks.py", m.path("socks.log")], user=True, log="socks.out")
    for d in ("cd", "cs", "dd", "de"):
        os.makedirs(m.path(d), exist_ok=True)
    m.bg(["containerd", "--root", m.path("cd"), "--state", m.path("cs"), "--address", m.path("containerd.sock")], log="containerd.log")
    wait_for(lambda: os.path.exists(m.path("containerd.sock")), 20)
    open(m.path("daemon.json"), "w").write('{"exec-opts": ["native.cgroupdriver=cgroupfs"]}')
    m.bg(["dockerd", "--data-root", m.path("dd"), "--exec-root", m.path("de"), "--pidfile", m.path("dockerd.pid"),
          "-H", "unix://" + m.path("docker.sock"), "--containerd", m.path("containerd.sock"), "--config-file", m.path("daemon.json")],
         log="dockerd.log")

    def d(*a, timeout=60):
        return m.root(["docker", "-H", "unix://" + m.path("docker.sock"), *a], timeout=timeout)
    if not wait_for(lambda: d("info").returncode == 0, 40, 0.5):
        row(g, "second Docker runs in the test network", "yes", scrub(open(m.path("dockerd.log")).read()[-400:]), False, "broken")
        return
    wait_for(lambda: sh(["docker", "image", "inspect", "busybox:stable"]).returncode == 0, 120, 1)
    sh(f"docker save busybox:stable | docker -H unix://{m.path('docker.sock')} load", timeout=60)
    ver = d("version", "-f", "{{.Server.Version}}").stdout.strip()
    # two networks of its own: the second one gets 172.19.0.0/16, which holds the address of the tunnel
    nets = [d("network", "create", x).returncode for x in ("one", "two")]
    sub = [d("network", "inspect", x, "-f", "{{(index .IPAM.Config 0).Subnet}}").stdout.strip() for x in ("bridge", "one", "two")]
    row(g, "address ranges Docker takes", "written down", f"Docker {ver}: default {sub[0]}, next {sub[1]}, {sub[2]}", True, "fact")
    once = f"echo x | nc -u -w1 {MARK4} 7020 & wget -T 1 -q -O /dev/null http://{MARK4}:7021/ & nslookup c.marker.test >/dev/null 2>&1 & wait"
    d("run", "-d", "--name", "sender", "busybox:stable", "sleep", "10000")

    def sending():
        while d("exec", "sender", "sh", "-c", once).returncode == 0:
            time.sleep(0.3)
    threading.Thread(target=sending, daemon=True).start()
    d("run", "-d", "--name", "web", "--network", "one", "-p", "8088:80", "busybox:stable", "sh", "-c",
      "mkdir -p /www; echo inside > /www/index.html; httpd -f -p 80 -h /www")
    d("run", "-d", "--name", "friend", "--network", "one", "busybox:stable", "sleep", "10000")
    d("run", "-d", "--name", "clash", "--network", "two", "busybox:stable", "sh", "-c",
      "mkdir -p /www; echo inside > /www/index.html; httpd -f -p 80 -h /www")
    time.sleep(2)
    clash_ip = d("inspect", "clash", "-f", "{{.NetworkSettings.Networks.two.IPAddress}}").stdout.strip()
    before = m.snapshot()

    def outside(t0, secs=4):
        time.sleep(secs)
        rec = [r for r in m.records(t0) if r.out and r.dst == MARK4 and r.dport in (7020, 7021)]
        dns = [r for r in m.records(t0) if r.out and "c.marker.test" in r.name]
        text = f"UDP {sum(r.proto == 17 for r in rec)}, TCP {sum(r.proto == 6 for r in rec)}, names {len(dns)}"
        late = sum(r.proto == 1 for r in dns)
        return text + (f" ({late} of them inside error messages)" if late else ""), len(rec) + len(dns)

    def reach():
        x = {}
        x["container to container"] = "yes" if "inside" in d("exec", "friend", "wget", "-T", "3", "-q", "-O", "-", "http://web/").stdout else "no"
        x["computer to container"] = "yes" if "inside" in m.user(["curl", "-s", "-m", "3", f"http://{ip_of('web', 'one')}/"]).stdout else "no"
        x["computer to published port"] = "yes" if "inside" in m.user(["curl", "-s", "-m", "3", "http://127.0.0.1:8088/"]).stdout else "no"
        x["home network to published port"] = "yes" if "inside" in sh(["curl", "-s", "-m", "3", f"http://{m.ip4}:8088/"]).stdout else "no"
        x["container to printer"] = "yes" if "hello" in d("exec", "friend", "wget", "-T", "3", "-q", "-O", "-", f"http://{m.printer}:8080/").stdout else "no"
        x["container in 172.19 from the computer"] = "yes" if "inside" in m.user(["curl", "-s", "-m", "3", f"http://{clash_ip}/"]).stdout else "no"
        return x

    def ip_of(name, net):
        return d("inspect", name, "-f", "{{.NetworkSettings.Networks.%s.IPAddress}}" % net).stdout.strip()

    t, k = outside(time.time())
    row(g, "counter test: container reaches the marker without block", "seen", t, k > 0, "counter")
    row(g, "what works without block", "all yes", reach(), all(v == "yes" for v in reach().values()), "fact")
    m.block(nft_block(through=False)); t0 = time.time()
    t, k = outside(t0)
    row(g, "block only on the way out of the computer (no rule for forwarded packets)", "containers still get out", t, k > 0, "counter")
    m.block(nft_block()); t0 = time.time()
    t, k = outside(t0)
    row(g, "block with a rule for forwarded packets", "0", t, k == 0)
    row(g, "what works behind the block, home network allowed", "written down", reach(), True, "fact")
    m.block(nft_block(home=False))
    was = m.root("sysctl -n net.bridge.bridge-nf-call-iptables").stdout.strip() or "module not loaded"
    for v in "01":
        m.root(f"sysctl -qw net.bridge.bridge-nf-call-iptables={v}")
        row(g, f"what works behind the block, home network not allowed, bridge-nf-call-iptables={v} (was {was})", "written down", reach(), True, "fact")
    m.root(f"sysctl -qw net.bridge.bridge-nf-call-iptables={was}")
    m.block(nft_block())
    now = m.snapshot()
    other = re.sub(r"table inet onionhop_block \{.*?\n\}\n", "", now["nft"], flags=re.S)
    row(g, "Docker's own rules while the block is up", "unchanged", "same" if other == before["nft"] else "different", other == before["nft"])
    m.start_tunnel(singbox())
    asked0 = sum(1 for _ in open(m.path("socks.log")))
    t0 = time.time()
    t, k = outside(t0, 4)
    asked = [json.loads(l) for l in open(m.path("socks.log"))][asked0:]
    row(g, "block and tunnel: container outside", "0", t, k == 0)
    hosts = sorted({f"{a[1]}:{a[2]}" for a in asked})
    row(g, "block and tunnel: container's TCP", "arrives at the port of Tor", hosts[:4], any("7021" in h for h in hosts))
    # what a container sees when it asks for a name
    dumps = [m.bg(["tcpdump", "-i", i, "-n", "-l", "-c", "40", "-Z", "root", "port", "53", "and", "not", "greater", "400"], log=f"names-{i}.txt") for i in ("docker0", TUN, "eth0")]
    time.sleep(1)
    said = ""
    for c in ("sender", "friend"):
        x = d("exec", c, "sh", "-c", "cat /etc/resolv.conf; nslookup page.test 2>&1; nslookup -type=a page.test 2>&1; wget -T 5 -O - http://page.test/ 2>&1")
        said += f"== {c}\n{x.stdout}{x.stderr}\n"
    [q.kill() for q in dumps]
    log = re.sub(r"\x1b\[[0-9;]*m", "", open(m.path("sing-box.log"), errors="replace").read())
    open(f"{way.OUTDIR}/docker-names.txt", "w").write(scrub(said + "".join(f"== {i}\n" + open(m.path(f"names-{i}.txt"), errors="replace").read()[:5000] for i in ("docker0", TUN, "eth0"))
        + "== tunnel program\n" + "\n".join([l for l in log.splitlines() if "page.test" in l or ":53" in l][-60:])))
    p = d("exec", "sender", "wget", "-T", "5", "-q", "-O", "-", "http://page.test/")
    row(g, "block and tunnel: a page by name from a container", "through!", (p.stdout + p.stderr).strip()[-90:], "through!" in p.stdout)
    p = d("exec", "friend", "wget", "-T", "5", "-q", "-O", "-", "http://page.test/")
    row(g, "the same from a network with Docker's own DNS", "through!", (p.stdout + p.stderr).strip()[-90:], "through!" in p.stdout)
    x = reach()
    row(g, "what works with block and tunnel (198.19.255.1/30)", "all yes", x, all(v == "yes" for v in x.values()))
    t0 = time.time()
    os.kill(m.sb_pid, signal.SIGKILL)
    t, k = outside(t0, 3)
    row(g, "tunnel program killed: container outside", "0", t, k == 0)
    # Docker changes its rules while the block is up
    d("run", "-d", "--name", "late", "-p", "8089:80", "busybox:stable", "sh", "-c", "mkdir -p /www; echo inside > /www/index.html; httpd -f -p 80 -h /www")
    late = "inside" in m.user(["curl", "-s", "-m", "3", "http://127.0.0.1:8089/"]).stdout
    d("rm", "-f", "late")
    m.block(nft_block(tun4="172.19.0.0/30"))
    m.start_tunnel(singbox(address="172.19.0.1/30"))
    x = reach()
    row(g, "tunnel with the address of the plan (172.19.0.1/30)", "container in 172.19 not reachable", x, x["container in 172.19 from the computer"] == "no", "counter")
    m.stop_tunnel()
    ok = m.release().returncode == 0
    after = m.snapshot()
    diff = {k: sorted(set(before[k].splitlines()) ^ set(after[k].splitlines()))[:6] for k in before if before[k] != after[k]}
    row(g, f"new container while blocked (works: {late}), then release: everything as before", "no difference", diff or "no difference", ok and not diff)
    t, k = outside(time.time())
    row(g, "container reaches the marker again after the release", "seen", t, k > 0, "counter")
    # the same block through iptables
    for v6 in (False, True):
        m.root([("ip6" if v6 else "ip") + "tables-restore", "--noflush", "-w", "5"], inp=ipt_block(v6))
    t, k = outside(time.time())
    row(g, "block by iptables (OUTPUT and FORWARD)", "0", t, k == 0)
    for v6 in (False, True):
        m.root([("ip6" if v6 else "ip") + "tables-restore", "--noflush", "-w", "5"], inp=ipt_release())
    after = m.snapshot()
    diff = {k: sorted(set(before[k].splitlines()) ^ set(after[k].splitlines()))[:6] for k in before if before[k] != after[k]}
    rest = [x for v in diff.values() for x in v if "hook output" not in x and "hook forward" not in x]
    row(g, "iptables block released, Docker's rules", "no difference, except an empty chain OUTPUT", diff or "no difference", not rest)
    for c in d("ps", "-aq").stdout.split():
        d("rm", "-f", c)


# ---------------------------------------------------------------- a virtual machine on a bridge
def vm_case(n):
    """A virtual machine in 'bridged' mode is a second cable at the same bridge. Here it is a namespace, no real VM."""
    g = "virtual machine on a bridge"
    m = Machine(n, "vm")
    m.up()
    m.root("ip link add br0 type bridge; ip link set br0 up; ip addr flush dev eth0; ip link set eth0 master br0; "
           f"ip addr add {m.ip4}/24 dev br0; ip route replace default via {m.router}; "
           "ip netns add guest 2>/dev/null; true")
    vm = bg(["unshare", "-n", "sleep", "10000"])
    time.sleep(0.5)
    sh(f"ip link add vmtap{n} type veth peer name eth0 netns {vm.pid}; ip link set vmtap{n} netns {m.pid}")
    m.root(f"ip link set vmtap{n} master br0; ip link set vmtap{n} up")
    guest = f"10.77.{n}.60"
    sh(["nsenter", "-t", str(vm.pid), "-n", "bash", "-c", f"ip link set lo up; ip link set eth0 up; ip addr add {guest}/24 dev eth0; ip route add default via {m.router}"])

    def send():
        t0 = time.time()
        for _ in range(3):
            sh(["nsenter", "-t", str(vm.pid), "-n", "python3", f"{HERE}/probe.py", "udp", MARK4, "7200", "2", "1", "-", "-", "0", "x"])
        time.sleep(0.4)
        return sum(1 for r in m.records(t0) if r.src == guest and r.dport == 7200)
    wait_for(lambda: send() > 0, 20)
    k = send()
    row(g, "without block", "seen", k, k > 0, "counter")
    m.block(nft_block())
    row(g, "computer itself behind the block, adapter is a bridge", "0", m.probe("udp", MARK4, 7201), "sent" not in m.probe("udp", MARK4, 7201))
    for v in "10":
        m.root(f"sysctl -qw net.bridge.bridge-nf-call-iptables={v}")
        k = send()
        row(g, f"guest behind the block of the computer, br_netfilter {'working' if v == '1' else 'off or not loaded'}", "written down", f"{k} of 6 packets get out", True, "fact")
    p = m.root(["nft", "-f", "-"], inp="table bridge onionhop_block { chain through { type filter hook forward priority 0; policy drop; }; }\n")
    k = send()
    row(g, "with a second table of the family 'bridge'", "0", f"{k} packets, {p.stderr.strip()[:100]}", k == 0)
    m.root("nft delete table bridge onionhop_block; nft delete table inet onionhop_block")
    k = send()
    row(g, "after the release", "seen", k, k > 0, "counter")


# ---------------------------------------------------------------- other distributions: their own nft and iptables, the kernel of the runner
DISTROS = {
    "debian:13": dict(update="apt-get update -qq", install="apt-get install -y -qq --no-install-recommends nftables iptables",
                      desktop="for p in nftables iptables firewalld ufw; do echo \"$p: priority $(apt-cache show $p | sed -n 's/^Priority: //p' | head -1)\"; done; "
                              "echo 'task-gnome-desktop brings:' $(apt-get -s install task-gnome-desktop 2>/dev/null | grep -oE '^Inst (nftables|iptables|firewalld|ufw) ' | tr '\\n' ' ')"),
    "ubuntu:24.04": dict(update="apt-get update -qq", install="apt-get install -y -qq --no-install-recommends nftables iptables",
                         desktop="for p in nftables iptables firewalld ufw; do echo \"$p: priority $(apt-cache show $p | sed -n 's/^Priority: //p' | head -1)\"; done; "
                                 "echo 'ubuntu-desktop-minimal and ubuntu-standard bring:' $(apt-get -s install ubuntu-desktop-minimal ubuntu-standard 2>/dev/null | grep -oE '^Inst (nftables|iptables|firewalld|ufw) ' | tr '\\n' ' ')"),
    "fedora:latest": dict(install="dnf install -y -q nftables iptables-nft",
                          desktop="echo 'firewalld brings:' $(dnf install --assumeno firewalld 2>&1 | grep -oE '^ *(nftables|iptables[a-z-]*|firewalld|python3-nftables) ' | tr -s ' \\n' ' '); "
                                  "echo 'group workstation-product names:' $(dnf group info workstation-product 2>/dev/null | grep -oE '(firewalld|iptables[a-z-]*|nftables)' | sort -u | tr '\\n' ' '); "
                                  "echo 'a package needs iptables:' $(dnf repoquery -q --whatrequires iptables-nft --qf '%{name} ' 2>/dev/null | tr -s ' \\n' ' ' | cut -c1-200)"),
    "archlinux:latest": dict(update="pacman -Sy --noconfirm", install="pacman -Sy --noconfirm --needed nftables iptables",
                             desktop="echo 'package base needs iproute2, which needs:' $(LC_ALL=C pacman -Si iproute2 | sed -n 's/^Depends On *: //p'); "
                                     "echo 'installed in the image:' $(pacman -Q | grep -E '^(iptables|nftables|iproute2)' | tr '\\n' ' ')"),
}


def distro(image):
    g = "distribution " + image
    name = "d-" + re.sub(r"\W", "", image)
    wait_for(lambda: sh(["docker", "image", "inspect", image]).returncode == 0, 200, 1)
    p = sh(["docker", "run", "-d", "--name", name, "--cap-add", "NET_ADMIN", image, "sleep", "3000"], timeout=60)
    if p.returncode:
        row(g, "container starts", "yes", scrub(p.stderr)[-200:], False, "broken")
        return

    def d(cmd, inp=None, timeout=300):
        return sh(["docker", "exec", "-i", name, "bash", "-c", cmd], inp=inp, timeout=timeout)
    pid = sh(["docker", "inspect", "-f", "{{.State.Pid}}", name]).stdout.strip()
    info = d("(. /etc/os-release; echo $PRETTY_NAME); for t in nft iptables ip6tables iptables-legacy; do echo $t: $(command -v $t || echo missing); done").stdout.split("\n")
    row(g, "in the bare image", "written down", "; ".join(x for x in info if x), True, "fact")
    d(DISTROS[image].get("update", "true"), timeout=200)
    row(g, "what a desktop installation brings", "written down", " ; ".join(x.strip() for x in d(DISTROS[image]["desktop"], timeout=200).stdout.split("\n") if x.strip())[:600], True, "fact")
    p = d(DISTROS[image]["install"] + " >/tmp/i.log 2>&1; echo $?; nft --version; iptables --version; ip6tables --version")
    row(g, "installed", "0", " | ".join(p.stdout.split("\n"))[:160], p.stdout.startswith("0"))
    # IPv6 inside, routed to the marker address
    k = list(DISTROS).index(image) + 2
    ns = ["nsenter", "-t", pid, "-n"]
    sh(ns + ["bash", "-c", f"sysctl -qw net.ipv6.conf.all.disable_ipv6=0 net.ipv6.conf.eth0.disable_ipv6=0; ip -6 addr add 2001:db8:d::{k}/64 dev eth0 nodad; ip -6 route add default via 2001:db8:d::1; ip -6 neigh replace 2001:db8:d::1 lladdr {open('/sys/class/net/docker0/address').read().strip()} dev eth0 nud permanent"])
    addr = [sh(["docker", "inspect", "-f", "{{.NetworkSettings.Networks.bridge.IPAddress}}", name]).stdout.strip(), f"2001:db8:d::{k}"]

    def send(who):
        t0 = time.time()
        for dst in (MARK4, MARK6):
            pre = ["setpriv", "--reuid=labuser", "--regid=labuser", "--init-groups"] if who == "user" else ["setpriv", f"--regid={GID}", "--clear-groups"]
            sh(ns + pre + ["python3", f"{HERE}/probe.py", "udp", dst, "7300", "2", "1", "-", "-", "0", "x"])
        time.sleep(1)
        rec = [r for r in read_pcap(f"{W}/docker0.pcap", set()) if r.t >= t0 and r.dport == 7300]
        if not any(r.src == addr[1] for r in rec):
            said = sh(ns + pre + ["python3", f"{HERE}/probe.py", "udp", MARK6, "7300", "2", "1", "-", "-", "0", "x"]).stdout.strip()
            with open(f"{way.OUTDIR}/distro-ipv6.txt", "a") as f:
                f.write(f"{image} {who}: {said}\n" + sh(ns + ["bash", "-c", f"ip -6 route get {MARK6}; ip -6 route; ip -6 addr show dev eth0; ip -6 neigh"]).stdout + "\n")
        return sum(r.src == addr[0] for r in rec), sum(r.src == addr[1] for r in rec)

    wait_for(lambda: min(send("user")) > 0, 15)

    def lists():
        return d("nft -s list ruleset; iptables-save | grep -v '^#' | sed 's/\\[.*//'; ip6tables-save | grep -v '^#' | sed 's/\\[.*//'").stdout
    a = send("user")
    row(g, "counter test: without block (IPv4, IPv6)", "seen", a, a[0] > 0 and a[1] > 0, "counter")
    before = lists()
    p = d("nft -f -", inp=nft_block())
    u, t = send("user"), send("gid")
    row(g, "nft block", "normal user 0, group goes", f"exit {p.returncode} {p.stderr.strip()[:120]}; user {u}, group {t}", p.returncode == 0 and sum(u) == 0 and min(t) > 0)
    p = d("nft delete table inet onionhop_block")
    row(g, "nft block released", "list as before, seen again", f"same list: {lists() == before}, user {send('user')}", lists() == before and min(send("user")) > 0)
    for tool in ("iptables", "iptables-legacy"):
        if tool == "iptables-legacy" and "missing" in d("command -v iptables-legacy-restore || echo missing").stdout:
            row(g, "iptables-legacy", "written down", "not there", True, "fact")
            continue
        six = tool.replace("iptables", "ip6tables")
        p = d(f"{tool}-restore --noflush -w 5", inp=ipt_block())
        q = d(f"{six}-restore --noflush -w 5", inp=ipt_block(True))
        u, t = send("user"), send("gid")
        row(g, f"{tool} block", "normal user 0, group goes", f"exit {p.returncode}/{q.returncode} {(p.stderr + q.stderr).strip()[:160]}; user {u}, group {t}", p.returncode + q.returncode == 0 and sum(u) == 0 and min(t) > 0)
        d(f"{tool}-restore --noflush -w 5", inp=ipt_release())
        d(f"{six}-restore --noflush -w 5", inp=ipt_release())
        left = lists()
        row(g, f"{tool} block released", "written down", f"seen again: {send('user')}; left over: {'nothing' if left == before else ' / '.join(x.strip() for x in left.splitlines() if x not in before.splitlines())[:300]}", min(send("user")) > 0)
        d("nft flush ruleset")
    # a table with an owner, needs a newer nft than the one of the runner
    text = nft_block(flags="owner, persist", delete_first=False).replace("\n", "; ") + "\n"
    bg(["docker", "exec", "-i", name, "bash", "-c", "(cat <<'E'\n" + text + "E\nsleep 60) | nft -i"], f"{W}/owner-{name}.log")
    time.sleep(1.5)
    there = "onionhop_block" in d("nft list tables").stdout
    if there:
        f = d("nft flush ruleset; nft list tables").stdout
        u = send("user")
        d("pkill -KILL -x nft || kill -9 $(grep -lx nft /proc/[0-9]*/comm | cut -d/ -f3)")
        time.sleep(0.5)
        k = d("nft list tables").stdout
        row(g, "table with 'flags owner, persist'", "written down", f"survives 'nft flush ruleset' of others: {'onionhop' in f}, user {u}; still there after its owner was killed: {'onionhop' in k}", True, "fact")
    else:
        row(g, "table with 'flags owner, persist'", "written down", "not taken: " + open(f"{W}/owner-{name}.log").read()[-160:].replace("\n", " "), True, "fact")
    sh(["docker", "rm", "-f", name])


def distros():
    mac = open("/sys/class/net/docker0/address").read().strip()
    sh("ip -6 addr add 2001:db8:d::1/64 dev docker0 nodad")
    bg(["tcpdump", "-i", "docker0", "-n", "-U", "--immediate-mode", "-s", "200", "-Z", "root", "-w", f"{W}/docker0.pcap"])
    ts = [threading.Thread(target=guarded, args=("distribution " + i, distro, i)) for i in DISTROS]
    [t.start() for t in ts]
    [t.join() for t in ts]


def guarded(group, f, *a):
    try:
        f(*a)
    except Exception as e:
        import traceback
        where = " < ".join(f"{os.path.basename(x.filename)}:{x.lineno}" for x in reversed(traceback.extract_tb(e.__traceback__)))
        row(group, "runs to the end", "yes", f"{type(e).__name__} at {where}: {scrub(str(e))[:300]}", False, "broken")
