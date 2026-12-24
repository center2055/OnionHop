# Bridge data for the first connection

The app starts from these files, because in a censored network it cannot download anything before Tor runs.
Later it refreshes them through Tor and keeps the newer copies in its own storage.

| File | Content | How to update |
|---|---|---|
| `map.json` | Tor's circumvention map, unchanged: transports and lines per country | `curl -fsS https://bridges.torproject.org/moat/circumvention/map -o map.json` |
| `builtin.txt` | Lines with fixed endpoints, for all transports that hide Tor | By hand, from `bridges` in the desktop's `OnionHop/tor/pluggable_transports/pt_config.json`, the snowflake lines of `https://bridges.torproject.org/moat/circumvention/builtin`, and the snowflake lines in the desktop's `BridgeSourceService.cs`. Without conjure, dnstt and `meek.azureedge.net`, which do not work here |
| `obfs4.txt`, `webtunnel.txt`, `vanilla.txt` | Snapshot of the tested bridges of [OnionHop-Bridges-Collector](https://github.com/center2055/OnionHop-Bridges-Collector) | `python -I android/scripts/snapshot-bridges.py`, before every release |

## Format of the `.txt` files

- UTF-8 without a byte order mark, one bridge per line as in a torrc, but without the word `Bridge`.
- A vanilla bridge has no transport, so its line starts with the address. It does not hide that Tor is used, so the app
  takes these only if the user has chosen them, never by itself.
- Lines that start with `#` are comments. The first line names the source and the date.
- A snapshot has at most 60 lines. No two webtunnel bridges have the same host, and no two of the others are in the
  same /16 network. The lines are a random choice and sorted, so that a list does not favour some bridges.

`BridgeAssetsTest` in `:core` checks every line with the same validator that the app uses.

## Known alarm

Secret scanners report the `sqscreds=` values in `map.json`. They are public credentials that the Tor Project issues
for reaching Snowflake through Amazon SQS. There is nothing to revoke.
