"""What the names of the lab mean. Every name is <token>.<class>.example, and the address says who was asked.

Last part of the address: 10 = the network's DNS server, 12 = the second one, 13 = the one of the other network,
14 = the one with a link-local address, 20 = the DNS server behind Tor, 66 = a DNS server on the internet that nobody may reach.
"""
import os

POOLS = {"net": 10, "net2": 12, "net3": 13, "netll": 14, "tor": 20, "leak53": 66}
CLASSES = {
    "web": ("192.0.2.", "2001:db8:1::"),       # an ordinary site
    "sited": ("192.0.2.", "2001:db8:1::"),     # by name: direct
    "siteb": ("192.0.2.", "2001:db8:1::"),     # by name: blocked
    "both": ("192.0.2.", "2001:db8:1::"),      # by name: blocked and direct
    "ads": ("192.0.2.", "2001:db8:1::"),       # category: blocked
    "adscc": ("203.0.113.", "2001:db8:cc::"),  # category: blocked, and its address lies in the direct country
    "catd": ("192.0.2.", "2001:db8:1::"),      # category: direct
    "slow": ("192.0.2.", "2001:db8:1::"),      # the DNS server behind Tor needs 4 seconds
    "slownet": ("192.0.2.", "2001:db8:1::"),   # the network's DNS server needs 4 seconds
    "cc4": ("203.0.113.", None),               # country: direct, only IPv4
    "mixed": ("203.0.113.", "2001:db8:1::"),   # IPv4 in the direct country, IPv6 elsewhere
    "mixblk": ("198.51.100.", "2001:db8:1::"), # IPv4 in the blocked country, IPv6 elsewhere
    "cc": ("203.0.113.", "2001:db8:cc::"),     # country: direct
    "cblk": ("198.51.100.", "2001:db8:bb::"),  # country: blocked
    "ccboth": ("203.0.112.", "2001:db8:cb::"), # in a direct and in a blocked country list
    "rng": ("45.10.20.", "2001:db8:10::"),     # address range: direct
    "rblk": ("45.10.30.", "2001:db8:11::"),    # address range: blocked
    "v4only": ("192.0.2.", None),
    "v6only": (None, "2001:db8:1::"),
    "front": ("192.0.2.", "2001:db8:1::"),     # front name of a bridge program
}
HOME = (".lan", ".home.arpa", ".local", ".corp.internal")
PRINTER = "192.168.77.50"


def lookup(name, qtype, pool):
    """(rcode, records)"""
    name = name.rstrip(".").lower()
    last = POOLS[pool]
    real = os.environ.get("LAB_REAL_COUNTRY_NET", "")
    if name.endswith(".in-addr.arpa") or name.endswith(".ip6.arpa"):
        return 0, [("PTR", f"ptr-from-{pool}.example")] if qtype == "PTR" else []
    if "." not in name or name.endswith(HOME):
        if pool in ("tor", "leak53") or not name.startswith("prn"):
            return 3, []
        return 0, [("A", PRINTER)] if qtype == "A" else []
    labels = name.split(".")
    if labels[-1] != "example" or len(labels) < 2 or name.startswith("nx"):
        return 3, []
    if qtype == "TXT":
        return 0, [("TXT", f"txt-from-{pool}")]
    if qtype == "SRV":
        return 0, [("SRV", f"srv-from-{pool}.example")]
    if qtype == "MX":
        return 0, [("MX", f"mx-from-{pool}.example")]
    if qtype in ("HTTPS", "SVCB"):
        return 0, [(qtype, f"alt-from-{pool}.example")]
    if labels[-2] == "real" and real:
        return 0, [("A", real + str(last))] if qtype == "A" else []
    four, six = CLASSES.get(labels[-2], CLASSES["web"])
    if qtype == "A" and four:
        return 0, [("A", four + str(last))]
    if qtype == "AAAA" and six and os.environ.get("LAB_NO_AAAA") != "1":
        return 0, [("AAAA", six + str(last))]
    return 0, []
