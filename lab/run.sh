#!/bin/bash
# Throwaway experiment E4 (Linux). Only on GitHub's machines.
[ "${ONIONHOP_DISPOSABLE_MACHINE:-}" = "1" ] || { echo "Not a disposable machine, stopping."; exit 0; }
mkdir -p out
export PYTHONUTF8=1
timeout -k 20 1500 python3 -u lab/e4.py || echo "script ended with code $?"
exit 0
