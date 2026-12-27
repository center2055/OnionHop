"""Reads the window of a program on Linux as a screen reader does, or presses a button in it.

    python3 read-window.py <process>               every name in the window, one in a line
    python3 read-window.py <process> <name>        presses the last button with this name, because a sheet lies over the page
"""
import sys

import gi

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib


def parts(node):
    yield node
    for place in range(node.get_child_count()):
        try:
            if (child := node.get_child_at_index(place)) is not None:
                yield from parts(child)
        except GLib.Error:
            pass  # It is gone since the page was counted.


def main():
    process, name = int(sys.argv[1]), sys.argv[2] if len(sys.argv) > 2 else None
    desktop = Atspi.get_desktop(0)
    desktop.set_cache_mask(Atspi.Cache.NONE)
    programs = [desktop.get_child_at_index(place) for place in range(desktop.get_child_count())]
    window = [part for program in programs if program is not None and program.get_process_id() == process for part in parts(program)]
    if name is None:
        print(*[part.get_name() for part in window if part.get_name()], sep="\n")
        return 0

    buttons = [part for part in window if part.get_name() == name and part.get_action_iface() is not None]
    if not buttons:
        print(f"There is no button '{name}'.", file=sys.stderr)
        return 1
    return 0 if buttons[-1].get_action_iface().do_action(0) else 1


sys.exit(main())
