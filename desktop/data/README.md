# Data of the desktop program

The program starts from these files, because in a censored network it cannot get anything before Tor runs. They were
taken once from the Android app in `android/`, only the numbers of the exit countries from OnionHop 3.13.
`AndroidCopyTests` compares both sides and fails when one of them is changed alone. A wanted difference is listed there
with its reason. All of them except this one and `bridge-cases.json` are built into `OnionHop.Core.dll`, where
`Bridges/Supply/BundledData.cs` reads them, and `Net/Certificates.cs` the authorities. All files are UTF-8 without a
byte order mark and end their lines with LF.

## countries.json

How hard a country makes it to reach Tor (`moderate`, `restricted`, `severe`), which kinds of bridges are tried there
first, and which IANA time zones hint at the country. `windowsTimeZones` are the names that Windows has for them, taken
from OnionHop 3.13; the Android app does not need them. Windows often has one zone for several countries. `unknown` is
for neighbours that must not be taken for one of the others. It comes from `Risk.kt` and `TimeZones.kt` in
`android/core`. It is changed by hand, here and there at the same time. Where `circumvention-map.json` lists a country,
the order starts as it does there.

## circumvention-map.json

Tor's own list of what works in which country, with the bridge lines for it, unchanged. It is `map.json` of the Android
app. Before a release: `curl -fsS https://bridges.torproject.org/moat/circumvention/map -o circumvention-map.json`.
Secret scanners report the `sqscreds=` values. They are public, the Tor Project hands them out for reaching Snowflake
through Amazon SQS.

## exit-countries.json

How many relays each country has, for the choice of an exit country before the first refresh. It is newer than the copy
of the Android app and comes from OnionHop 3.13. Before a release it is counted again from
`https://onionoo.torproject.org/details?type=relay&running=true&fields=country,country_name,flags`: all running relays
of a country, those with the flag `Guard` as entry nodes and those with the flag `Exit` as exit nodes, sorted by name.

## bridges/builtin.txt

Bridges that Tor Browser or OnionHop 3.13 have built in, for obfs4, webtunnel, Snowflake and meek, one per line as in a
torrc but without the word `Bridge`. It is changed by hand; the lines of Tor Browser are at
`https://bridges.torproject.org/moat/circumvention/builtin`. Conjure is left out, because V4 does not have it, and so are
the three dnstt lines of 3.13, which come back together with dnstt.

## bridges/obfs4.txt, webtunnel.txt and vanilla.txt

At most 60 tested bridges of each kind from
[OnionHop-Bridges-Collector](https://github.com/center2055/OnionHop-Bridges-Collector). The first line names the date. No
two webtunnel bridges have the same host, and no two of the others are in the same /16 network. All three are the same
files as in the Android app. Before a release `python -I android/scripts/snapshot-bridges.py` renews the copies there,
which are then copied here. The bridges in `vanilla.txt` do not hide that Tor is used, so neither app takes them by
itself, only for people who choose them.

## authorities.pem

The authorities that have signed for Tor's bridge service, for the places of the lists and for the public WebTunnel
bridges: Let's Encrypt (ISRG), Google (GTS) and Sectigo, each with a key of the older and of the newer kind. A new Windows
does not have them and gets one from Microsoft when it is needed first. OnionHop does not allow such a fetch, because it
goes past Tor, so it brings them along (`Net/Certificates.cs`). Without them it would take working WebTunnel bridges for
dead. They are copied from the list of Mozilla, and the file names the SHA-256 of each. The first one that ends is ISRG Root
X1, on 2035-06-04. Before a release the run of `ci/bridges.sh` says whether they are still enough for the bridges in this
folder. The Android app does not need them, Android has them.

## bridge-cases.json

What has to come out when a bridge line or a pasted text is read, in a form that every language can use. It is not part
of the program. The cases are those of the Kotlin tests in `android/core`, with addresses that are kept free for
documentation, and all of them were run against the Kotlin code. One answer is different on purpose: Conjure is
`NotSupportedAnyMore` here and `UNKNOWN_TRANSPORT` there. `raw` is the line that goes into the torrc. New cases are
written by hand, and into the Kotlin tests at the same time.
