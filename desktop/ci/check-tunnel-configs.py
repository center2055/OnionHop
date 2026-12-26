"""Shows every stored tunnel configuration to the real sing-box.

    python check-tunnel-configs.py <sing-box> <file for the result> <system> [<system> ...]

It writes small site lists to the places that the configurations name, so it runs only on a throwaway machine of GitHub.
"""
import json
import os
import pathlib
import subprocess
import sys

CONFIGS = pathlib.Path(__file__).parent.parent / "tests" / "OnionHop.Tests" / "Tunnel" / "configs"


def make_list(box, name, target):
    """A country holds addresses, a category holds names."""
    rule = {"ip_cidr": ["198.51.100.0/24"]} if name.startswith("geoip-") else {"domain_suffix": ["ads.example"]}
    target.parent.mkdir(parents=True, exist_ok=True)
    source = target.with_suffix(".json")
    source.write_text(json.dumps({"version": 2, "rules": [rule]}))
    subprocess.run([box, "rule-set", "compile", str(source), "-o", str(target)], check=True, timeout=30)


def check(box, file):
    for entry in json.loads(file.read_text(encoding="utf-8"))["route"].get("rule_set", []):
        make_list(box, entry["tag"], pathlib.Path(entry["path"]))
    done = subprocess.run([box, "check", "--disable-color", "-c", str(file)], capture_output=True, text=True, timeout=30)
    return "" if done.returncode == 0 else (done.stdout + done.stderr).strip() or f"exit code {done.returncode}"


def main(box, result, systems):
    files = [file for system in systems for file in sorted(CONFIGS.glob(f"*.{system}.json"))]
    problems = {file.stem: problem for file in files if (problem := check(box, file))}
    # A program that accepts everything would prove nothing.
    wrong = pathlib.Path(result).with_suffix(".wrong.json")
    wrong.write_text('{"route": {"rules": [{"process_path_regexp": ["."], "outbound": "tor"}]}}')
    if not check(box, wrong):
        problems["counter test"] = "sing-box accepts a field that does not exist"

    version = subprocess.run([box, "version"], capture_output=True, text=True, timeout=30).stdout.splitlines()[0]
    lines = [f"## {'RED' if problems or not files else 'GREEN'}: {version} accepts {len(files) - len(problems.keys() & {file.stem for file in files})} of {len(files)} configurations ({', '.join(systems)})"]
    lines += [f"- {name}: `{problem}`" for name, problem in problems.items()]
    pathlib.Path(result).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if os.environ.get("ONIONHOP_DISPOSABLE_MACHINE") != "1":
    sys.exit("This writes to folders of the system. It runs only on a throwaway machine.")
main(sys.argv[1], sys.argv[2], sys.argv[3:])
