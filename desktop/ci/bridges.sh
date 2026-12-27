#!/usr/bin/env bash
# Measures the bridge test and the supply with the real bridge program and the public bridges: bash ci/bridges.sh
# Gets the bundled programs of this system and runs RealBridgesTests. They print numbers only, no bridge and no address.
# Never fails, because every failed run sends a mail: what came out is in the summary of the run and in bridges-result.txt.
set -uo pipefail
cd "$(dirname "$0")/.."

result="$PWD/artifacts/bridges-result.txt"
mkdir -p artifacts
: > "$result"

finish() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    { echo "## Public bridges on $system: $1"; echo '```'; tail -c 30000 "$result"; echo '```'; } >> "$GITHUB_STEP_SUMMARY"
  fi
  exit 0
}

case "$(uname -s)" in
  Linux) system=linux-x64 ;;
  *) system=win-x64 ;;
esac

if ! dotnet build OnionHop.slnx -c Release -v quiet --nologo 2>&1 | tail -20 | tee -a "$result"; then finish "THE BUILD FAILED"; fi

package="$(mktemp -d)/package"
if ! dotnet artifacts/bin/OnionHop.Fetch/release/OnionHop.Fetch.dll fetch "$system" "$package"; then
  echo "The programs could not be fetched." | tee -a "$result"
  finish "NOTHING TRIED"
fi

run() { ONIONHOP_REAL_TOR="$package" dotnet artifacts/bin/OnionHop.Tests/release/OnionHop.Tests.dll -noLogo -noColor -showLiveOutput "$@" 2>&1 | tee -a "$result"; return "${PIPESTATUS[0]}"; }

outcome=GREEN
if [ "$system" = win-x64 ]; then
  package=$(cygpath -w "$package")

  # A new Windows does not have this authority (data/isrg-root-x1.pem). It comes back as soon as another program needs it.
  powershell -NoProfile -NonInteractive -Command 'Get-ChildItem Cert:\LocalMachine\AuthRoot, Cert:\LocalMachine\Root | Where-Object Thumbprint -eq CABD2A79A1076A31F21D253635CB039D4329A5E8 | Remove-Item' 2>&1 | tee -a "$result"
  run -method "*.The_lists_come_on_a_new_Windows_too" || outcome=RED
fi
run -class "*.RealBridgesTests" || outcome=RED
finish "$outcome"
