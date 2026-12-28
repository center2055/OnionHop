"""A program that belongs into Tor and never stops sending, for tunnel-linux.sh: tunnel-sender.py <file>

It ends when the file is there. It does the same as tunnel-sender.ps1, and packets.py looks for it in what went over the
network: while the tunnel starts or ends and while Tor is away nothing of it may be there. Each packet is of a new
connection, as if a program had just begun with it. Nobody has any of these addresses."""
import os
import socket
import subprocess
import sys
import time

if not os.environ.get("CI") or not os.environ.get("ONIONHOP_DISPOSABLE_MACHINE"):
    sys.exit("This is not a machine that is thrown away. Nothing was done.")

WORDS = b"from the sender of the test"
UDP = [(socket.AF_INET, "198.51.100.250"), (socket.AF_INET6, "2001:db8:77::fa")]


def once(number, before):
    for family, address in UDP:
        with socket.socket(family, socket.SOCK_DGRAM) as sender:
            try:
                sender.sendto(WORDS, (address, 9))
            except OSError:
                pass
    if number % 5:
        return before

    # Closed before Linux asks a second time, or a question from outside would be repeated when the tunnel stands.
    if before:
        before.close()

    # A look-up takes as long as it takes, so it has a process of its own.
    subprocess.Popen(["timeout", "4", "getent", "ahosts", f"onionhopsender{number}.example.com"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    connection = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    connection.setblocking(False)
    try:
        connection.connect(("192.0.2.250", 80))
    except OSError:
        pass
    return connection


def main():
    number, connection = 0, None
    while not os.path.exists(sys.argv[1]):
        connection = once(number, connection)
        number += 1
        time.sleep(0.2)


main()
