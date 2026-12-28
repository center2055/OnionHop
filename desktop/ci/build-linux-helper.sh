#!/usr/bin/env bash
# Builds the helper for Linux as it is shipped: bash ci/build-linux-helper.sh <system, such as linux-x64> <folder>
# It becomes machine code and needs at least the C library of the system that it was built on. So it is built in a container
# with the oldest one that OnionHop supports, and runs everywhere from there on.
set -euo pipefail
cd "$(dirname "$0")/.."
system=$1 folder=$(cd "$2" && pwd)
dotnet=$(dirname "$(readlink -f "$(command -v dotnet)")")

docker run --rm -v "$PWD:/source:ro" -v "$dotnet:/dotnet:ro" -v "$folder:/out" \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 -e DEBIAN_FRONTEND=noninteractive \
  ubuntu:22.04 bash -euc '
    apt-get update -qq
    apt-get install -y -qq --no-install-recommends ca-certificates clang libssl3 zlib1g-dev > /dev/null
    mkdir /work
    tar -C /source --exclude=./artifacts -cf - . | tar -C /work -xf -
    cd /work
    /dotnet/dotnet publish src/OnionHop.Helper -c Release -r "$1" -v quiet -nologo -o /helper
    install -m 755 -o "$2" -g "$3" /helper/OnionHopHelper /out/
  ' build "$system" "$(id -u)" "$(id -g)"
