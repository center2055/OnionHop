#!/system/bin/sh
# Runs on the emulator as the shell user, which is another app from Android's point of view. Asks the Tor Project
# whether the request came through Tor, and prints no address.
command -v curl || echo "no curl"
for try in 1 2 3; do
  answer="$(curl -sS -m 40 https://check.torproject.org/api/ip 2>&1)"
  case "$answer" in
    *'"IsTor":true'*) echo "IsTor: true"; exit 0 ;;
    *'"IsTor":false'*) echo "IsTor: false"; exit 0 ;;
  esac
  echo "try $try: $answer" | sed -E 's/([0-9]{1,3}\.){3}[0-9]{1,3}/[ip]/g'
  sleep 2
done
ip rule 2>&1 | grep -c tun
