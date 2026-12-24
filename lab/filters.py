"""Compares two lists of 'netsh wfp show filters': what came, what went, what changed.

filters.py <before.xml> <after.xml>
"""
import sys
import xml.etree.ElementTree as ET


def read(path):
    found = {}
    for item in ET.parse(path).getroot().iter("filters"):
        for entry in item.findall("item"):
            for volatile in ("filterId", "effectiveWeight"):
                node = entry.find(volatile)
                if node is not None:
                    entry.remove(node)
            name = (entry.findtext("displayData/name") or "").strip()
            found[entry.findtext("filterKey")] = (name, ET.tostring(entry, encoding="unicode"))
    return found


before, after = read(sys.argv[1]), read(sys.argv[2])
came = [after[key][0] for key in after.keys() - before.keys()]
went = [before[key][0] for key in before.keys() - after.keys()]
changed = [after[key][0] for key in after.keys() & before.keys() if after[key][1] != before[key][1]]
print(f"before {len(before)}, after {len(after)}, new {len(came)}, gone {len(went)}, changed {len(changed)}")
for title, names in (("new", came), ("gone", went), ("changed", changed)):
    for name in sorted(set(names))[:12]:
        print(f"  {title}: {names.count(name)} x {name}")
