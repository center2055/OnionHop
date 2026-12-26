#!/bin/bash
# Experiment E5 on Linux. Only for a throwaway machine of GitHub: it makes network namespaces, starts a
# tunnel inside one of them and installs programs. It always ends with 0; the outcome is in out/result.md.
if [ "${ONIONHOP_DISPOSABLE_MACHINE:-}" != "1" ]; then
    echo "This only runs on a throwaway machine (ONIONHOP_DISPOSABLE_MACHINE=1)."
    exit 0
fi
cd "$(dirname "$0")/.." || exit 0
mkdir -p out
timeout --signal=INT --kill-after=30 1500 python3 "lab/${1:-linux.py}" > out/run.log 2>&1 < /dev/null
echo "the script ended with $?" >> out/run.log
sudo pkill -x sing-box; sudo pkill -x tor
sudo chown -R "$(id -u)" out 2>/dev/null
tail -n 150 out/run.log
exit 0
