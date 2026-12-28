#!/usr/bin/env bash
# Connects on a network that blocks Tor, as people in many countries have it: bash ci/censored.sh
#   Round 1: all public relays are blocked.
#   Round 2: the same, and nothing but web traffic gets out.
#   Round 3: nothing gets out at all.
# Each round is measured three times, every time like the first start of the program: with the normal settings and nothing
# learned before. Then once with the clock of Iran and once with that of Moscow, because there OnionHop guesses the country
# and begins in another way.
# OnionHop runs in a container, and the firewall stands between that and the internet, like that of a provider. What it stops
# is gone without a word, because that is what takes the longest. On the computer itself a program would be told at once that
# its packet was not let out. The machine keeps its own connection, or GitHub would give it up.
# Before the rounds it tries scan, with real bridges and without a way out.
# It changes the firewall, so it runs only on a machine of GitHub. It never fails, because every failed run sends a mail:
# what came out is in censored-result.txt, which the workflow puts into the summary of the run.
set -uo pipefail
cd "$(dirname "$0")/.."

if [ "${CI:-}" != true ] || [ -z "${ONIONHOP_DISPOSABLE_MACHINE:-}" ]; then
  echo "This changes the firewall, so it runs only on machines that are thrown away afterwards."
  exit 0
fi

relays_url='https://onionoo.torproject.org/details?type=relay&running=true&fields=or_addresses'
result="$PWD/artifacts/censored-result.txt"
work=$(mktemp -d)
mkdir -p artifacts
: > "$result"
failed=0

hide() { sed -E 's/\b(127\.[0-9.]+)\b/<\1>/g; s/(^|[^<0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}/\1[ip]/g; s/<(127\.[0-9.]+)>/\1/g; s/([0-9a-fA-F]{1,4}:){2,}[0-9a-fA-F:]+/[ip]/g'; }
say() { printf '%s\n' "$@" | hide | tee -a "$result"; }
check() { # check <what it should be> <expected> <what came out>
  if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; failed=1; fi
}

rule() { sudo iptables -A censor "$@"; }
block() { # block <round>
  sudo iptables -N censor
  [ "$1" = 3 ] || rule -m set --match-set relays dst -j DROP
  if [ "$1" = 2 ]; then
    rule -p tcp -m multiport --dports 80,443 -j RETURN
    rule -p udp --dport 53 -j RETURN
  fi
  [ "$1" = 1 ] || rule -j DROP
  sudo iptables -I DOCKER-USER -i docker0 -j censor
}
unblock() {
  sudo iptables -D DOCKER-USER -i docker0 -j censor
  sudo iptables -F censor
  sudo iptables -X censor
} 2> /dev/null

# A small computer of its own, with an empty home that is thrown away afterwards.
person() { # person <time zone> <words for OnionHop>
  local zone=$1
  shift
  docker run --rm -i --init --name person --user 1000 --env HOME=/home/person --env TZ="$zone" --volume "$work/onionhop:/onionhop:ro" person /onionhop/OnionHopV3.Cli "$@"
}

finish() {
  unblock
  if [ "$failed" = 0 ]; then say GREEN; else say RED; fi
  exit 0
}
trap finish EXIT

if ! bash ci/build-command-line.sh linux-x64 "$work/onionhop" without-artihop > "$work/build.txt" 2>&1; then
  failed=1; say "The build failed." "$(tail -20 "$work/build.txt")"; exit
fi
chmod 755 "$work"
if ! docker build -q -t person - > "$work/build.txt" 2>&1 << 'END'
FROM debian:stable-slim
RUN apt-get update -qq && apt-get install -y -qq ca-certificates curl tzdata && useradd --uid 1000 --create-home person
END
then
  failed=1; say "The container was not built." "$(tail -20 "$work/build.txt")"; exit
fi

command -v ipset > /dev/null || sudo NEEDRESTART_SUSPEND=1 apt-get install -y -qq ipset > /dev/null
sudo ipset create relays hash:ip maxelem 100000
curl -sSf -m 90 --retry 3 "$relays_url" | jq -r '[.relays[].or_addresses[] | select(startswith("[") | not) | sub(":[0-9]+$"; "")] | unique[] | "add relays \(.)"' | sudo ipset restore 2> /dev/null
count=$(sudo ipset list relays | grep -c '^[0-9]')
if [ "$count" -lt 3000 ]; then failed=1; say "Only $count relays in the list, so the test would say nothing."; exit; fi
say "$count addresses of relays are blocked."

milliseconds() { echo $(($(date +%s%N) / 1000000)); }
in_seconds() { printf '%d.%d s' $(($1 / 1000)) $(($1 % 1000 / 100)); }

# What it shows on the screen, for a round that went wrong.
show() { sed 's/^/      /' "$work/out.txt" "$work/err.txt"; }

measure() { # measure <round> <number> [time zone of the computer]
  local round=$1 zone=${3:-UTC} name="round $1, start $2${3:+ in $3}" began took id kind
  : > "$work/out.txt"
  block "$round"
  began=$(milliseconds)
  person "$zone" connect > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
  id=$!
  until grep -q '^Connected via' "$work/out.txt" || ! kill -0 $id 2> /dev/null || [ $(($(milliseconds) - began)) -gt 420000 ]; do sleep 0.1; done
  took=$(($(milliseconds) - began))

  if [ "$round" = 3 ]; then
    docker stop -t 60 person > /dev/null 2>&1
    wait $id
    check "$name: it ends with 1" 1 $?
    check "$name: it says that nothing gets out" 1 "$(grep -c '^Not connected\. .*nothing gets out' "$work/err.txt")"
    check "$name: within one minute" yes "$([ "$took" -lt 60000 ] && echo yes || echo no)"
    say "TIME  $name: $(in_seconds "$took") until it said so"
  else
    kind=$(sed -n 's/^Connected via \(.*\) after .*/\1/p' "$work/out.txt")
    check "$name: it connects through a bridge" yes "$([ -n "$kind" ] && [ "$kind" != direct ] && echo yes || echo no)"
    check "$name: a page through Tor says so" true "$(docker exec person curl -s --max-time 60 --retry 2 --retry-all-errors --socks5-hostname 127.0.0.1:9050 https://check.torproject.org/api/ip | jq -r .IsTor)"
    say "TIME  $name: $(in_seconds "$took") until it was connected, with ${kind:-nothing}"
    docker stop -t 60 person > /dev/null 2>&1
    wait $id
    check "$name: it ends with 0" 0 $?
  fi
  unblock

  { grep -E '^\[|^Looking|did not work' "$work/out.txt"; grep '^Not connected' "$work/err.txt"; } | sed 's/^/      /' | hide | tee -a "$result"
  if [ "$failed" = 1 ] && [ ! -e "$work/shown" ]; then
    touch "$work/shown"
    say "$(show | tail -40)"
    explain "$round" "$zone"
  fi
}

# Once more with the log, to see why. The program takes everything out of it that names a bridge or a computer.
explain() { # explain <round> <time zone>
  say "Once more round $1 with the log:"
  block "$1"
  { echo "logs on"; echo connect; } | person "$2" > "$work/out.txt" 2> "$work/err.txt" &
  local id=$!
  for _ in $(seq 420); do kill -0 $id 2> /dev/null || break; sleep 1; done
  docker stop -t 60 person > /dev/null 2>&1
  wait $id
  unblock
  say "$(show | tail -120)"
}

# The test of the bridges that somebody asks for. The addresses of the bridges are only in the files.
scan() { # scan <limit in seconds> <arguments>
  local limit=$1
  shift
  began=$(milliseconds)
  # After the limit it gets a Ctrl+C.
  person UTC scan "$@" > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
  local id=$!
  (sleep "$limit"; docker kill --signal INT person; sleep 30; docker kill person) > /dev/null 2>&1 &
  local watch=$!
  wait $id
  code=$?
  kill $watch 2> /dev/null
  took=$(($(milliseconds) - began))
}

# If the block is not what it should be, all the rest says nothing.
say "== The block"
reaches() { docker run --rm person timeout 5 bash -c "exec 3<> /dev/tcp/$1/443" 2> /dev/null; echo $?; }
relay=$(sudo ipset list relays | awk '/^[0-9]/ { last = $1 } END { print last }')
block 1
check "a relay gives no answer, not even a refusal" 124 "$(reaches "$relay")"
check "a website is there" 0 "$(reaches check.torproject.org)"
unblock
block 3
check "nobody gives an answer" 124 "$(reaches 9.9.9.9)"
check "a UDP packet vanishes without a word" 0 "$(docker run --rm person bash -c 'echo > /dev/udp/9.9.9.9/53 && sleep 1 && echo > /dev/udp/9.9.9.9/53' 2> /dev/null; echo $?)"
check "the machine itself is still connected" 0 "$(curl -s --max-time 20 -o /dev/null https://check.torproject.org; echo $?)"
unblock

say "== Scan"
for kind in obfs4 webtunnel; do
  scan 120 "$kind" 10 --json
  check "scan $kind: it ends with 0" 0 "$code"
  check "scan $kind: the fields of 3.13 and nothing else" "$kind number number 3" "$(jq -r '"\(.type) \(.scanned | type) \(.reachable | type) \(length)"' "$work/out.txt")"
  check "scan $kind: some of them answer" yes "$(jq -r 'if .reachable > 0 then "yes" else "no" end' "$work/out.txt")"
  check "scan $kind: it says who can see it" 1 "$(grep -c 'Your provider can see which servers' "$work/err.txt")"
  say "TIME  scan $kind: $(in_seconds "$took"), $(jq -r '"\(.reachable) of \(.scanned) answered"' "$work/out.txt")"
done
scan 3 automatic 200
check "scan: Ctrl+C ends it with 130" 130 "$code"
check "scan: and at once" yes "$([ "$took" -lt 6000 ] && echo yes || echo no)"
say "TIME  scan: Ctrl+C came after 3 s, and it was over after $(in_seconds "$took")"
block 3
scan 120 obfs4 10 --json
unblock
check "scan without a way out: it ends with 1" 1 "$code"
check "scan without a way out: it says so" 1 "$(grep -c 'nothing gets out' "$work/err.txt")"
say "TIME  scan without a way out: $(in_seconds "$took")"

for round in 1 2 3; do
  say "== Round $round"
  for number in 1 2 3; do measure "$round" "$number"; done
  measure "$round" 4 Asia/Tehran
  measure "$round" 5 Europe/Moscow
done
sudo ipset destroy relays
