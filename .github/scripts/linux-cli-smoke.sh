#!/bin/bash
# Smoke test for a published Linux CLI folder: every bundled binary must start on this machine's
# architecture, and with "connect" the CLI must reach Tor and stop cleanly on SIGTERM (#89).
#
# Usage: linux-cli-smoke.sh <cli dir> [binaries|runtime|connect|smart|tun|tun-mixed-blocked] [lan interface]
# smart connects with Smart Connect, which must check that traffic gets through Tor (#98).
# runtime checks only the bundled programs, without the CLI (the AppImage's usr/bin, #95).
# With an interface, connect shares the proxy on that one (--lan-interface), else on all (--lan on).
# tun runs as a normal user and expects pkexec to start the tunnel as root (#90); see
# linux-tun-pkexec-test.sh for the container it needs. That container has a firewall that drops
# incoming traffic, like ufw and firewalld (#97): tun must work behind it with the default stack,
# and tun-mixed-blocked shows that the firewall is real by not getting through with the Mixed stack.
set -u

DIR="$1"
MODE="${2:-binaries}"
LAN_INTERFACE="${3:-}"

fail() {
    echo "::error::$1"
    exit 1
}

# 126/127: the file could not be executed at all; above 128: killed by a signal (SIGILL, SIGSEGV...).
# A tool that is still running when the timeout ends it (124) did start.
starts() {
    local name="$1"
    shift
    timeout 120 "$@" >/tmp/smoke-out.txt 2>&1
    local code=$?
    if [ "$code" -eq 126 ] || [ "$code" -eq 127 ] || [ "$code" -gt 128 ]; then
        cat /tmp/smoke-out.txt
        fail "$name does not run here (exit $code)"
    fi
    echo "ok  $name: $(head -n 1 /tmp/smoke-out.txt)"
}

check_binaries() {
    starts "OnionHop CLI" "$DIR/OnionHopV3.Cli" version
    check_runtime
}

check_runtime() {
    # The x64 expert bundle's tor has no rpath; TorService puts its folder on LD_LIBRARY_PATH too.
    starts tor env LD_LIBRARY_PATH="$DIR/tor" "$DIR/tor/tor" --version
    starts lyrebird "$DIR/tor/pluggable_transports/lyrebird" -version
    starts conjure-client "$DIR/tor/pluggable_transports/conjure-client" -h
    starts webtunnel-client "$DIR/tor/pluggable_transports/webtunnel-client" -h
    starts dnstt-client "$DIR/tor/pluggable_transports/dnstt-client" -h
    starts artihop "$DIR/artihop/artihop" --version
    starts snowflake-proxy "$DIR/snowflake/snowflake-proxy" -version
    starts sing-box "$DIR/vpn/sing-box" version
    starts xray "$DIR/vpn/xray" version
}

process_running() {
    local p
    for p in /proc/[0-9]*; do
        if [ "$(cat "$p/comm" 2>/dev/null)" = "$1" ]; then
            return 0
        fi
    done
    return 1
}

tor_running() {
    process_running tor
}

tun_up() {
    ip -o link show 2>/dev/null | grep -qi onionhop
}

connect_and_terminate() {
    local log cli code i
    log="$(mktemp)"
    if [ -n "$LAN_INTERFACE" ]; then
        "$DIR/OnionHopV3.Cli" connect --smart off --proxy-scope local --lan-interface "$LAN_INTERFACE" >"$log" 2>&1 &
    else
        "$DIR/OnionHopV3.Cli" connect --smart off --proxy-scope local --lan on >"$log" 2>&1 &
    fi
    cli=$!

    # Emulated ARM is slow: give Tor up to six minutes.
    for i in $(seq 1 120); do
        grep -q "disconnect and exit" "$log" && break
        kill -0 "$cli" 2>/dev/null || break
        sleep 3
    done
    cat "$log"
    if ! grep -q "Connected via" "$log"; then
        kill -9 "$cli" 2>/dev/null
        fail "the CLI did not connect"
    fi
    grep -q "Shared with your network" "$log" || fail "LAN sharing did not report its endpoints"
    tor_running || fail "tor is not running while connected"

    kill -TERM "$cli"
    for i in $(seq 1 60); do
        kill -0 "$cli" 2>/dev/null || break
        sleep 1
    done
    if kill -0 "$cli" 2>/dev/null; then
        kill -9 "$cli"
        fail "the CLI was still running 60 s after SIGTERM"
    fi
    wait "$cli"
    code=$?
    tail -n 3 "$log"
    [ "$code" -eq 0 ] || fail "the CLI exited with $code after SIGTERM (expected 0)"
    sleep 2
    if tor_running; then
        fail "tor was left running after SIGTERM"
    fi
    echo "ok  connected, then SIGTERM disconnected cleanly and stopped tor"
}

tun_connect_and_terminate() {
    local log cli code i
    log="$(mktemp)"
    "$DIR/OnionHopV3.Cli" connect --mode tun --smart off --proxy-scope local >"$log" 2>&1 &
    cli=$!

    for i in $(seq 1 100); do
        grep -q "disconnect and exit" "$log" && break
        kill -0 "$cli" 2>/dev/null || break
        sleep 3
    done
    cat "$log"
    if ! grep -q "Connected via" "$log"; then
        kill -9 "$cli" 2>/dev/null
        fail "the CLI did not connect in TUN mode"
    fi
    grep -q "through polkit" "$log" || fail "TUN mode did not ask for root through pkexec"
    tun_up || fail "no OnionHop TUN interface while connected"
    process_running sing-box || fail "the tunnel core is not running"

    # No proxy set: the request leaves through the tunnel, so it reaches the web through Tor.
    curl -s --max-time 90 https://check.torproject.org/api/ip >/tmp/tun-check.txt 2>&1
    cat /tmp/tun-check.txt
    grep -q '"IsTor":true' /tmp/tun-check.txt || fail "traffic without a proxy did not go through Tor"

    kill -TERM "$cli"
    for i in $(seq 1 60); do
        kill -0 "$cli" 2>/dev/null || break
        sleep 1
    done
    if kill -0 "$cli" 2>/dev/null; then
        kill -9 "$cli"
        fail "the CLI was still running 60 s after SIGTERM"
    fi
    wait "$cli"
    code=$?
    tail -n 3 "$log"
    [ "$code" -eq 0 ] || fail "the CLI exited with $code after SIGTERM (expected 0)"
    sleep 3
    tun_up && fail "the TUN interface was left up after SIGTERM"
    process_running sing-box && fail "the root tunnel core was left running after SIGTERM"
    tor_running && fail "tor was left running after SIGTERM"
    echo "ok  TUN mode as a normal user: pkexec started the tunnel, traffic went through Tor, SIGTERM took it down"
}

# Smart Connect does not trust "connected" alone any more: after an attempt connects it sends a few
# requests through Tor and only keeps the connection if they are answered (#98). On a runner with a
# working network the check has to pass on the first strategy.
smart_connect_checks_traffic() {
    local log cli i
    log="$(mktemp)"
    "$DIR/OnionHopV3.Cli" connect --smart on --proxy-scope local >"$log" 2>&1 &
    cli=$!

    for i in $(seq 1 120); do
        grep -q "disconnect and exit" "$log" && break
        kill -0 "$cli" 2>/dev/null || break
        sleep 3
    done
    cat "$log"

    kill -TERM "$cli" 2>/dev/null
    for i in $(seq 1 60); do
        kill -0 "$cli" 2>/dev/null || break
        sleep 1
    done
    kill -9 "$cli" 2>/dev/null
    wait "$cli" 2>/dev/null

    grep -q "Connected via" "$log" || fail "the CLI did not connect with Smart Connect"
    grep -q "traffic gets through Tor (" "$log" || fail "Smart Connect did not report its traffic check"
    if grep -q "test requests got through" "$log"; then
        fail "the traffic check failed on a working network"
    fi
    echo "ok  Smart Connect connected and its traffic check passed"
}

# With the Mixed stack the tunnel core hands TCP to the kernel through the tunnel interface, and a
# firewall that drops incoming traffic drops it there: names resolve, nothing connects (#97). The
# test container has such a firewall. If the Mixed stack did get through it, the firewall would not
# be doing what ufw does, and the tun test above would have proved nothing about #97.
tun_mixed_is_blocked() {
    local log cli i
    log="$(mktemp)"
    "$DIR/OnionHopV3.Cli" connect --mode tun --tun-stack mixed --smart off --proxy-scope local >"$log" 2>&1 &
    cli=$!

    for i in $(seq 1 100); do
        grep -q "disconnect and exit" "$log" && break
        kill -0 "$cli" 2>/dev/null || break
        sleep 3
    done
    if ! grep -q "Connected via" "$log"; then
        cat "$log"
        kill -9 "$cli" 2>/dev/null
        fail "the CLI did not connect in TUN mode with the Mixed stack"
    fi

    curl -s --max-time 40 https://check.torproject.org/api/ip >/tmp/tun-mixed.txt 2>&1
    local reached=$?
    cat /tmp/tun-mixed.txt

    kill -TERM "$cli"
    for i in $(seq 1 60); do
        kill -0 "$cli" 2>/dev/null || break
        sleep 1
    done
    kill -9 "$cli" 2>/dev/null
    wait "$cli" 2>/dev/null

    if [ "$reached" -eq 0 ] && grep -q '"IsTor":true' /tmp/tun-mixed.txt; then
        fail "the Mixed stack got through the firewall, so this container's firewall is not like ufw's"
    fi
    echo "ok  the Mixed stack is blocked by the firewall (curl exit $reached), as in #97"
}

case "$MODE" in
    binaries) check_binaries ;;
    runtime) check_runtime ;;
    connect) connect_and_terminate ;;
    smart) smart_connect_checks_traffic ;;
    tun) tun_connect_and_terminate ;;
    tun-mixed-blocked) tun_mixed_is_blocked ;;
    *) fail "unknown mode $MODE" ;;
esac
