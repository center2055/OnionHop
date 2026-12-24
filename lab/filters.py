"""Compares two lists of 'netsh wfp show filters': what came and what went. Keys, numbers, the
provider's own data (a running number) and the key of the provider context (new every time) are left out: Windows sets
its firewall filters anew when an adapter comes.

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
            for volatile in ("filterId", "effectiveWeight", "filterKey", "providerData", "providerContextKey"):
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

# What exactly is different in a filter that has the same name and layer on both sides?
old = {(name, layer): text for (name, layer, text) in went}
shown = collections.Counter()
for (name, layer, text) in came:
    other = old.get((name, layer))
    if other and other != text:
        a, b = re.findall(r"<[^/][^>]*>[^<]*", other), re.findall(r"<[^/][^>]*>[^<]*", text)
        shown[" | ".join(f"{x.strip()} -> {y.strip()}" for x, y in zip(a, b) if x != y)[:200] or f"{len(a)} parts -> {len(b)} parts"] += 1
for text, number in shown.most_common(5):
    print(f"  difference: {number} x {text}")
