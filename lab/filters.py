"""Compares two lists of 'netsh wfp show filters': what came and what went. Keys and numbers are left out, because
Windows gives its own firewall filters new ones every time a rule changes.

filters.py <before.xml> <after.xml>
"""
import collections
import re
import sys
import xml.etree.ElementTree as ET


def read(path):
    found = collections.Counter()
    for item in ET.parse(path).getroot().iter("filters"):
        for entry in item.findall("item"):
            for volatile in ("filterId", "effectiveWeight", "filterKey"):
                node = entry.find(volatile)
                if node is not None:
                    entry.remove(node)
            name = (entry.findtext("displayData/name") or "").strip()
            layer = entry.findtext("layerKey") or ""
            found[name, layer, re.sub(r"\s+", " ", ET.tostring(entry, encoding="unicode"))] += 1
    return found


before, after = read(sys.argv[1]), read(sys.argv[2])
came, went = after - before, before - after
print(f"before {sum(before.values())}, after {sum(after.values())}, new {sum(came.values())}, gone {sum(went.values())}")
for title, entries in (("new", came), ("gone", went)):
    names = collections.Counter()
    for (name, layer, _), number in entries.items():
        names[name, layer] += number
    for (name, layer), number in names.most_common(12):
        print(f"  {title}: {number} x {name} ({layer})")
