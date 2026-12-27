"""Reads the window of a program on Linux as a screen reader does, or uses something in it.

    python3 read-window.py <process>                  every name in the window, one in a line. Avalonia gives a part without
                                                      a name the name of its kind, such as Border
    python3 read-window.py <process> --lines          only the names of the lines of lists
    python3 read-window.py <process> --text <words>   the whole last name that begins with these words, also if it is long
    python3 read-window.py <process> --tip <name>     what the last part with this name says besides its name
    python3 read-window.py <process> <name>           uses the last part with this name, because a sheet lies over the page: a
                                                      button is pressed, a line of a list is chosen, a field gets the keyboard
"""
import sys

import gi

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib


def ask(question, *words, otherwise=None):
    """A part that has gone since the page was counted does not answer any more. The others still count."""
    try:
        return question(*words)
    except GLib.Error:
        return otherwise


def parts(node):
    yield node
    for place in range(ask(node.get_child_count, otherwise=0)):
        if (child := ask(node.get_child_at_index, place)) is not None:
            yield from parts(child)


def way_to_use(part):
    """What a person would do with it. None: nothing, it is only a text."""
    if ask(part.get_role) == Atspi.Role.ENTRY:
        return lambda: part.get_component_iface().grab_focus()

    # Everything that lies in something with a menu says that it can show this menu.
    action = ask(part.get_action_iface)
    return None if action is None or ask(action.get_action_name, 0) in (None, "show menu") else lambda: action.do_action(0)


def main():
    process, words = int(sys.argv[1]), sys.argv[2:]
    wish = words[0] if words and words[0].startswith("--") else None
    name = words[-1] if words else None
    desktop = Atspi.get_desktop(0)
    desktop.set_cache_mask(Atspi.Cache.NONE)
    programs = [ask(desktop.get_child_at_index, place) for place in range(desktop.get_child_count())]
    # The first of this process. A window of the system to choose a file answers as a second one, and that can take for ever.
    first = next((program for program in programs if program is not None and ask(program.get_process_id) == process), None)
    window = [] if first is None else list(parts(first))
    if name is None or wish == "--lines":
        print(*filter(None, [ask(part.get_name) for part in window if name is None or ask(part.get_role) == Atspi.Role.LIST_ITEM]), sep="\n")
        return 0

    if wish == "--text":
        print(next((text for part in reversed(window) if (text := ask(part.get_name, otherwise="")).startswith(name)), ""))
        return 0

    named = [part for part in window if ask(part.get_name) == name]
    if wish == "--tip":
        print(next(filter(None, [ask(part.get_description) for part in reversed(named)]), ""))
        return 0

    ways = [way for way in map(way_to_use, named) if way is not None]
    if not ways:
        print(f"Nothing with the name '{name}' can be used. There is: {[ask(part.get_role_name) for part in named]}", file=sys.stderr)
        return 1
    return 0 if ways[-1]() else 1


sys.exit(main())
