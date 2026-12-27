"""Prints the name of the country of an address, as the list says that comes with Tor: country-of.py <folder of Tor> <address>"""
import ipaddress
import pathlib
import sys

NAMES = pathlib.Path(__file__).resolve().parent.parent / "src" / "OnionHop.App" / "Languages" / "countries.txt"


def main():
    address = ipaddress.ip_address(sys.argv[2])
    ranges = pathlib.Path(sys.argv[1], "geoip6" if address.version == 6 else "geoip")
    read = (lambda text: int(ipaddress.IPv6Address(text))) if address.version == 6 else int
    for line in ranges.read_text(encoding="utf-8").splitlines():
        if not line or line.startswith("#"):
            continue
        first, last, code = line.split(",")
        if read(first) <= int(address) <= read(last):
            return next((name.split("\t")[1] for name in NAMES.read_text(encoding="utf-8").splitlines() if name.startswith(f"{code}\t")), code)
    return "no country"


print(main())
