"""Writes the sing-box config of the experiment: the order of the rules is the one of section 7a of the plan.

singbox_config.py <target> <folder of the programs> <strict: on|off> <stack> <epoch 0..7> <log file> <name of the adapter> [split|one] [rules]

split: four routes instead of one default route, so that a spare route to nowhere can stand behind them.
rules: a list with commas. Without it the first plan is written: everything of Tor's programs goes out.
  all     the first plan again, but with the other parts below
  tcp     only TCP of Tor's programs goes out, the names that they need are in names.txt next to the target
  udp     also the UDP of the bridge program from port 1024 on (Snowflake)
  home    the home network is allowed
  range   the addresses in range.txt go out directly, as with a rule of the user for a range or a country
  apart   sing-box keeps UDP apart by target address and port, not only by the port of the sender
  one     the plan of E1 for Windows and Linux (oneplan.py) with a range rule and a name rule, instead of all of the above but "home"
"""
import json
import os
import sys

target, core, strict, stack, epoch, log, adapter = sys.argv[1:8]
routes = (sys.argv[8:9] or ["one"])[0]
rules = set((sys.argv[9:10] or [""])[0].split(",")) - {""}
epoch = int(epoch) % 7   # part 7 holds the address of the tunnel itself
WAYS = {"direct": 19051, "obfs4": 19052, "webtunnel": 19053, "snowflake": 19054}

config = {
    "log": {"level": "debug", "timestamp": True, "output": log},
    "dns": {
        "servers": [
            # The network's own DNS. On Windows sing-box reads the adapters itself and asks from its own process,
            # so the block lets the question out by the path of the program.
            {"tag": "network", "type": "local"},
            {"tag": "through-tor", "type": "tcp", "server": "1.1.1.1", "detour": "tor-direct"},
            # Another part of the range at every start: an old fake address never means another site.
            {"tag": "fake", "type": "fakeip", "inet4_range": f"198.{18 + epoch // 4}.{(epoch % 4) * 64}.0/18",
             "inet6_range": f"fc00:{epoch:x}::/32"},
        ],
        "rules": [
            {"query_type": ["A", "AAAA"], "action": "route", "server": "fake", "rewrite_ttl": 1},
            {"query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR"},
        ],
        "final": "through-tor",
    },
    "inbounds": [{
        "type": "tun", "tag": "tun-in", "interface_name": adapter,
        "address": ["172.19.0.1/30", "fdfe:dcba:9876::1/126"],
        "auto_route": True, "strict_route": strict == "on", "stack": stack,
    }],
    "outbounds": [
        *[{"type": "socks", "tag": f"tor-{way}", "server": "127.0.0.1", "server_port": port, "version": "5"}
          for way, port in WAYS.items()],
        {"type": "direct", "tag": "direct"},
    ],
    "route": {
        "auto_detect_interface": True,
        "default_domain_resolver": "network",
        "rules": [
            # 1. Tor and the bridge programs by full path.
            {"process_path": [f"{core}\\tor\\tor.exe", f"{core}\\tor\\pluggable_transports\\lyrebird.exe"], "outbound": "direct"},
            # LAB ONLY: the programs of GitHub's machine, or the job dies.
            {"process_path_regex": [r"(?i)\\(Runner\.(Listener|Worker)\.exe|hosted-compute-agent|provjobd\.exe\d*|WaAppAgent\.exe|WindowsAzureGuestAgent\.exe)$"],
             "outbound": "direct"},
            # 2. DNS questions into the tunnel's own DNS part.
            {"port": 53, "action": "hijack-dns"},
            # LAB ONLY: the marker addresses would only load Tor with useless requests.
            {"ip_cidr": ["203.0.113.0/24", "2001:db8::/32"], "action": "reject"},
            # 10. One program per way, each with its own Tor. UDP is refused first.
            {"network": ["udp", "icmp"], "action": "reject"},
            *[{"process_path": [f"C:\\onionhop-lab\\marker\\page-{way}.exe"], "outbound": f"tor-{way}"} for way in WAYS],
        ],
        # 11. Everything else.
        "final": "tor-direct",
    },
}
if rules:
    # What the reports of E1 and E2 on Linux ask for: other addresses, a list of names, TCP only.
    tor, bridge, stand_in = f"{core}\\tor\\tor.exe", f"{core}\\tor\\pluggable_transports\\lyrebird.exe", "C:\\onionhop-lab\\holder\\marker.exe"
    names_file = os.path.join(os.path.dirname(target), "names.txt")
    names = open(names_file, encoding="utf-8-sig").read().split() if os.path.exists(names_file) else []
    config["inbounds"][0]["address"] = ["198.19.255.1/30", "fdfe:dcba:9876::1/126"]
    if "apart" in rules:
        config["inbounds"][0]["udp_mapping"] = "address_and_port_dependent"
    fake = config["dns"]["servers"][2]
    fake.update(inet4_range=f"198.{18 + epoch // 4}.{(epoch % 4) * 64}.0/18", inet6_range=f"fd6f:6e69:6f6e:{epoch:x}::/64")
    for rule in config["dns"]["rules"]:
        if rule.get("server") == "fake":
            rule["rewrite_ttl"] = 5
    if names:
        config["dns"]["rules"].insert(0, {"domain": names, "server": "network"})
    old = config["route"]["rules"]
    lab_runner, lab_marker, ways = dict(old[1], network="tcp"), dict(old[3], no_drop=True), old[5:]
    new = [lab_runner]
    if "all" in rules:
        new.append({"process_path": [tor, bridge, stand_in], "outbound": "direct"})
    new += [{"port": 53, "action": "hijack-dns"},
            {"ip_cidr": ["198.18.0.0/15", "fd6f:6e69:6f6e::/48"], "action": "reject", "no_drop": True}]
    if "tcp" in rules:
        new.append({"process_path": [tor, bridge, stand_in], "network": "tcp", "outbound": "direct"})
    if "udp" in rules:
        new.append({"process_path": [bridge, stand_in], "network": "udp", "port_range": ["1024:65535"], "outbound": "direct"})
    if "home" in rules:
        # The block closes port 853 at home only for what does not go through the tunnel program.
        new.append({"ip_is_private": True, "port": 853, "action": "reject", "no_drop": True})
        new.append({"ip_is_private": True, "outbound": "direct"})
    if "range" in rules:
        new.append({"ip_cidr": open(os.path.join(os.path.dirname(target), "range.txt"), encoding="utf-8-sig").read().split(), "outbound": "direct"})
    config["route"]["rules"] = new + [lab_marker, {"network": ["udp", "icmp"], "action": "reject", "no_drop": True}] + ways
if "one" in rules:
    import oneplan
    config = oneplan.build({
        "system": "windows", "default": "tor", "epoch": epoch, "interface": adapter, "log": log, "socks": WAYS["direct"], "dns": "1.1.1.1",
        "engine": [tor, bridge, stand_in], "engine_udp": True, "engine_names": names, "local": "home" in rules,
        "check": {"name": "www.torproject.org", "port": 443, "login": "check"},
        "apps": [{"paths": [f"C:\\onionhop-lab\\marker\\page-{way}.exe"], "path": "tor", "login": way} for way in WAYS],
        "sites": [{"kind": "domain", "value": "blocked.example", "path": "blocked"}, {"kind": "range", "value": "198.51.100.0/24", "path": "direct"}],
        "switch_port": 19200, "switch_secret": "lab"})
    for outbound in config["outbounds"]:
        for way, port in WAYS.items():
            if outbound["tag"] == f"tor-{way}":
                outbound["server_port"] = port     # LAB ONLY: one Tor per way, else a login of the same Tor
    config["inbounds"][0].update(strict_route=strict == "on", stack=stack)
    order = config["route"]["rules"]
    home = next(i for i, rule in enumerate(order) if rule.get("ip_is_private"))
    order.insert(home + 1, lab_marker)
    if "home" in rules:
        # New from the second look at E2: the block closes port 853 at home only for what does not go through the tunnel program.
        order.insert(home, {"ip_is_private": True, "port": 853, "action": "reject", "no_drop": True})
    order.insert(0, lab_runner)
if routes == "split":
    config["inbounds"][0]["route_address"] = ["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2",
                                              "::/2", "4000::/2", "8000::/2", "c000::/2"]
with open(target, "w", encoding="utf-8") as file:
    json.dump(config, file, indent=1)
