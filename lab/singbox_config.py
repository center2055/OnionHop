"""Writes the sing-box config of the experiment: the order of the rules is the one of section 7a of the plan.

singbox_config.py <target> <folder of the programs> <strict: on|off> <stack> <epoch 0..7> <log file> <name of the adapter> [split]

split: four routes instead of one default route, so that a spare route to nowhere can stand behind them.
"""
import json
import sys

target, core, strict, stack, epoch, log, adapter = sys.argv[1:8]
epoch = int(epoch)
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
if sys.argv[8:] == ["split"]:
    config["inbounds"][0]["route_address"] = ["0.0.0.0/2", "64.0.0.0/2", "128.0.0.0/2", "192.0.0.0/2",
                                              "::/2", "4000::/2", "8000::/2", "c000::/2"]
with open(target, "w", encoding="utf-8") as file:
    json.dump(config, file, indent=1)
