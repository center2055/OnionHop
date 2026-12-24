#!/usr/bin/env python3
"""Puts a snapshot of the OnionHop collector's tested bridges into the app's assets.

Usage: python -I android/scripts/snapshot-bridges.py

The format of the files is described in app/src/main/assets/bridges/README.md. Bridge lines are never printed,
because the output of CI jobs is public.
"""

import datetime
import random
import re
import sys
import urllib.request
from pathlib import Path

MIRRORS = (
    "https://raw.githubusercontent.com/center2055/OnionHop-Bridges-Collector/main/bridge/",
    "https://center2055.github.io/OnionHop-Bridges-Collector/bridge/",
)
ASSETS = Path(__file__).resolve().parent.parent / "app/src/main/assets/bridges"
TIMEOUT_SECONDS = 25
MAX_DOWNLOAD_BYTES = 2_000_000
MAX_LINES = 60
# Fewer lines than this mean that the collector has a problem. The old snapshot is better then.
MIN_LINES = 20
MAX_ARGUMENT_BYTES = 510

# Strict patterns for our own lists. `spread` is what no two lines may share: the host of a webtunnel bridge and the
# network of the others, so that blocking one of them costs one line only.
PATTERNS = {
    "obfs4": re.compile(
        r"obfs4 (?P<spread>\d{1,3}\.\d{1,3})\.\d{1,3}\.\d{1,3}:\d{1,5} [0-9A-Fa-f]{40}"
        r" cert=[A-Za-z0-9+/]{70} iat-mode=[012]"
    ),
    "webtunnel": re.compile(
        r"webtunnel \S+:\d{1,5} [0-9A-Fa-f]{40}(?: [a-z-]+=[!-~]+)*?"
        r" url=https://(?P<spread>[A-Za-z0-9.-]+)(?::\d+)?(?:/[!-~]*)?(?: [a-z-]+=[!-~]+)*"
    ),
    "vanilla": re.compile(r"(?P<spread>\d{1,3}\.\d{1,3})\.\d{1,3}\.\d{1,3}:\d{1,5} [0-9A-Fa-f]{40}"),
}


def download(name: str) -> str:
    for mirror in MIRRORS:
        try:
            with urllib.request.urlopen(mirror + name, timeout=TIMEOUT_SECONDS) as response:
                return response.read(MAX_DOWNLOAD_BYTES).decode("utf-8-sig")
        except OSError as error:
            print(f"{name}: a mirror failed ({type(error).__name__})", file=sys.stderr)
    return ""


def argument_bytes(line: str) -> int:
    return len(";".join(word for word in line.split() if "=" in word).encode())


def usable_lines(text: str, pattern: re.Pattern[str]) -> list[str]:
    """One random line for each `spread` value."""
    lines = [" ".join(line.split()) for line in text.splitlines()]
    random.shuffle(lines)
    chosen: dict[str, str] = {}
    for line in lines:
        match = pattern.fullmatch(line)
        if match and not re.search(r'[#"\\]', line) and argument_bytes(line) <= MAX_ARGUMENT_BYTES:
            chosen.setdefault(match["spread"].lower(), line)
    return list(chosen.values())


def main() -> None:
    today = datetime.datetime.now(datetime.timezone.utc).date()
    kept = []
    for transport, pattern in PATTERNS.items():
        name = f"{transport}_tested.txt"
        lines = usable_lines(download(name), pattern)
        path = ASSETS / f"{transport}.txt"
        if len(lines) < MIN_LINES:
            print(f"{name}: only {len(lines)} usable lines", file=sys.stderr)
            kept.append(path.name)
            continue
        snapshot = sorted(lines[:MAX_LINES])
        header = f"# {name} of OnionHop-Bridges-Collector, {today}, made by snapshot-bridges.py\n"
        path.write_text(header + "\n".join(snapshot) + "\n", encoding="utf-8", newline="\n")
        print(f"{path.name}: {len(snapshot)} lines")

    if kept:
        sys.exit(f"Not renewed, so the old one stays: {', '.join(kept)}")


if __name__ == "__main__":
    main()
