# Changelog

## v3.13 (2026-12-24)

What changes when you update
- **The system proxy is switched on once for everyone.** In Proxy Mode, browsers and other programs only use Tor when the system proxy is on. After a fresh install, and after any session in TUN mode or with "Local proxy only", it was saved as off without anyone choosing that: OnionHop said it was connected, but your programs went out without Tor. It is now on from the start, and a session in another mode no longer changes your choice. If you want it off, turn it off again after the update; it then stays off.
- **"DNS leak protection" is switched off in the same moment, if the system proxy was off.** It had no effect without the proxy, and switched on it can block names in your home network. Programs that use the proxy send their names through Tor either way. You can switch it on in Settings. New installations have it on.
- **The bridge type starts as "Automatic"** instead of obfs4. Earlier versions saved "obfs4" for everyone, also for people who never picked it. If Smart Connect is on, such a saved "obfs4" is switched to "Automatic" once, because it had no effect there until now. If you want obfs4 first, pick it again.
- **OnionHop tells you when a new version is out.** The setting "Check for updates" was off by default, and even when it was on, its result was not shown anywhere. Now Home shows a small notice with the new version, a button that opens the download page in your browser, and an X that hides this version. OnionHop asks GitHub about once a day, only while connected and only through Tor, and installs nothing by itself. The check is now on by default and is switched on once for everyone; if you turn it off after that, it stays off. If you cannot connect, the About page shows a new version too, but it then asks GitHub directly, not through Tor.
- **Command line: a typing mistake no longer connects in the wrong mode.** `connect --mode vpn` or a misspelled option was ignored, and OnionHop connected in Proxy Mode. It now says what is wrong, connects nothing and ends with exit code 2. This applies to unknown options and to wrong values of `--mode`, `--proxy-scope`, `--bridges`, `--bridge-type`, `--bridge-source`, `--tun-stack` and `--engine`. If you start OnionHop from a script or a service, check its options once.

Protection
- **The kill switch also works when the administrator helper stops (Windows).** In TUN mode a helper process with administrator rights runs the tunnel. If it crashed or no longer answered, OnionHop disconnected without blocking your traffic, even with the kill switch on. Now the kill switch blocks it. Windows asks for permission again for this; if you decline, nothing is blocked.
- **TUN mode comes back after an IPv6 error (Windows).** If Windows took the IPv6 address away from the tunnel during a session, the restart of the tunnel canceled itself, and Home still said "Connected" without a tunnel.
- **Split tunneling finds apps with spaces in their name**, such as Epic Games Launcher, and with sing-box it no longer cares about upper and lower case. Before, such apps could connect directly although you had chosen Tor. If you picked such an app, please check it once in the app picker. An app that is set to connect directly and was missed for the same reason now does connect directly.
- **Split tunneling: letting an app such as Docker Desktop bypass Tor no longer lets other programs bypass it** that are named after one of its words. On macOS and Linux, several names typed on one line now count as one name, and those apps go through Tor; put each app on its own line.
- **macOS split tunneling: choosing an app such as Google Chrome includes its helper programs**, which do most of its networking.
- **Your own bridge list is never replaced by public bridges.** If you chose your own list and no line in it can be used, OnionHop now tells you instead of quietly connecting through public bridges. If the list is empty and Smart Connect is on, Smart Connect chooses the way as before.
- **The log no longer shows the secrets of your bridges.** Bridge lines that OnionHop or Tor cannot read, and the fingerprints of your bridges, no longer appear in it.
- **The system proxy no longer points at a Tor that is gone.** It could be switched on again while OnionHop was disconnecting.
- **Two OnionHops at the same time no longer get in each other's way (Windows).** Connecting or disconnecting the command line version could switch off the system proxy or the DNS leak protection of the app, and the other way round.

No more broken internet after a crash or a shutdown
- **The system proxy is put back first** when the computer shuts down or you log off. On Linux and macOS a logout or `kill` ended OnionHop without putting it back at all, and no website opened after that.
- **A system proxy left by a crash or a power cut is cleared** when OnionHop starts (Windows) or at the next disconnect (Linux and macOS).
- **A crash or a power cut no longer takes away your DNS (Windows).** With "DNS leak protection" in Proxy Mode, a rule sends all name lookups to Tor. It stayed behind, and no program could find a website until you connected and disconnected again. It is now removed when OnionHop ends for any reason, and after a power cut Windows removes it at the next start.
- **A tunnel that keeps running without OnionHop no longer leaves you offline (Windows).** If the administrator helper crashed in TUN mode, its tunnel could run on and block everything, even after "Restore internet". OnionHop now ends it, or Home tells you to press Connect, which ends it. The same happened when OnionHop itself ran as administrator and crashed. Its tunnel now ends with it. With the kill switch on, nothing gets out until you open OnionHop and restore the internet or connect.
- **Uninstalling turns Tor-only mode off (Windows).** If you had switched it on after installing, the uninstaller left it on, and Windows Firewall kept blocking every program although OnionHop was gone. If this happened to you, install OnionHop again and turn Tor-only mode off under Settings, Privacy & Security, or just uninstall this version again.
- **Closing OnionHop with the kill switch on no longer blocks the internet (Windows).** If you closed it while connected in TUN mode, the kill switch took the end of the tunnel for a crash and blocked everything, although OnionHop was gone.
- **Uninstalling cleans up, too (Windows).** It closes OnionHop first, so the tunnel ends, and removes the system proxy, the DNS rule and the kill switch's block if a crash left them behind.
- **An update disconnects properly first (Windows).** The installer ended OnionHop by force. The system proxy and the DNS rule stayed behind, and no website opened until you connected again.
- **Opening OnionHop while it is busy or closing works (Windows).** It started a second OnionHop, or nothing happened.
- **Closing the window of the command line version disconnects properly (Windows).**

Connecting
- **Smart Connect uses the bridge type and the exit relay you picked.** With Smart Connect on, OnionHop chose the bridge type itself and ignored an exit relay pinned under Settings, Advanced or on the Relays page. If bridges are on and you picked a type, that type is now tried first. If it does not get through, the other ways follow as before, and the log says what was used instead. A pinned exit relay now applies to every attempt with the Classic engine, and `--exit-fingerprint` works with Smart Connect in the command line version too. With bridges off, or with the type "Automatic", Smart Connect picks the way into Tor as before.
- **A pinned exit relay that is gone is named right away.** Tor never finishes connecting without it, and OnionHop only reported a timeout. It now asks Tor whether the relay is still listed. If it is not, OnionHop stops and tells you to clear or change it. With "Strict manual exit fingerprint" off, it now really continues with another exit relay. The same happens with a relay that Tor has marked as a bad exit, because Tor never uses it.
- **Smart Connect only remembers failures of the network.** A missing component, a tunnel that did not start or no internet at all counted as "this bridge type does not work here" for two days, and Smart Connect forgot which way had worked last.
- **Cancel no longer blocks the next connect.** If you canceled while OnionHop was still checking or downloading its components, every later connect did nothing until you restarted it.
- **One slow answer no longer ends the connection (Windows).** On a busy computer a single late answer from the administrator helper was enough to disconnect TUN mode.
- **DNS leak protection no longer gets in the way of bridges that are found by name (Windows):** webtunnel, Snowflake, meek, conjure and dnstt. With these, and with the Arti and ArtiHop engines, OnionHop does not send all name lookups of the computer through Tor in Proxy Mode. If your proxy behavior is "System proxy (SOCKS browser/.onion)", Chrome and Edge then look up names themselves and your provider sees which websites you open; choose "System proxy (all apps)" to prevent that. The log warns you.

Bridges
- **Applying a saved bridge no longer breaks snowflake and webtunnel bridges** that are already in your list. If a line was damaged earlier, please paste it again.
- **Your bridges are kept.** "Use Working as Bridges", `scan --use` and "Restore default settings" deleted the bridges you had before. They are now kept in the scanner's Saved tab. "Clear all" there asks first, and the tab opens quickly with hundreds of bridges.

Linux
- **Starting with the system works with the AppImage.** The autostart entry pointed to a temporary folder that is gone after a restart, and paths with spaces did not work either. OnionHop repairs an existing entry the next time you open it.
- **KDE: Proxy Mode also sets KDE's own proxy setting**, which Chrome and KDE's programs use, and puts it back afterwards. If the proxy could not be set on a desktop, OnionHop now says so instead of showing it as on; the same on macOS.
- **SOCKS only: an older web proxy address in the system settings no longer takes the web traffic away from Tor.**
- **The copy buttons work on more systems.** Nothing was copied in an X11 session when wl-clipboard was installed, or when neither wl-clipboard nor xclip was there. In Wayland sessions, clipboard protection now really clears what was copied.

Other
- **No more IP lookup every 15 seconds while disconnected.** While it was not connected, OnionHop asked a public "what is my IP" service for your address every 15 seconds, also when it was minimized to the tray. It now asks only when it needs to: when the app starts, after disconnecting, when you press "Refresh IP" or restore the internet after the kill switch, when your computer moves to another network or another VPN is turned on or off, when you open the window after a longer time, and when you connect. If a lookup fails, it tries three more times and then stops. In TUN mode, "Tunnel verified" now appears only when OnionHop has looked up your own address shortly before connecting, on the same network. Before, it could compare with an address from hours ago.
- **The history on the About page shows every release again.** After the first release of the Android app it only listed that one. It now lists the desktop releases only.
- **No more dead link on the About page (#100).** The GitHub account of Delta-Kronecker, whose project our bridge collector is based on, no longer exists. The credit stays, without the link. The bridge lists come from our own collector and are not affected.

Updates
- **Tor's advice for censored countries** is from 2026-12-24 (before: 2026-10-14). The bridges for Russia changed. If an older OnionHop had saved a copy that is older than the one in the package, the newer one is used. The list of countries with Tor relays is up to date too.

## v3.12.2 (2026-12-12)

Fixes
- **Linux: one set of window buttons (#99).** On Linux the desktop always draws its own title bar with minimize, maximize and close, and OnionHop added its own three buttons below it. OnionHop now uses only the system title bar on Linux, like on macOS, and the setting "Use native window chrome" is shown only on Windows, where it still switches between the two.

Updates
- **Tor 0.4.9.18** from Tor Browser 16.0.4 (before: 0.4.9.17), in every package. It replaces the directory authority "bastet" with the new "sekhmet" and updates the fallback directories. tor now uses OpenSSL 3.5.10. lyrebird stays at 0.10.0.
- **Arti 2.9.0** (before: 2.8.0) for the Arti engine on Windows. It contains three security fixes: a fix to Arti's process hardening on Windows, an updated curve25519-dalek for a problem on processors with AVX-512, and a fix for a crash in directory handling. It also removes "bastet" as a directory authority because of a possible compromise, and adds "sekhmet".
- **ArtiHop 0.4.0**, now built on Arti 2.9 (before: ArtiHop 0.3.0 on Arti 2.8), with the same directory authority change and the curve25519-dalek and directory fixes.
- **sing-box 1.14.9** (before: 1.14.4), bug fixes only.

## v3.12.1 (2026-12-05)

Fixes
- **Smart Connect checks that traffic gets through (#98).** On a network that slows down or cuts Tor connections, Tor can finish connecting while almost nothing gets through it. Smart Connect counted such a connection as working, stayed on it, and tried the same way first on the next connect. After connecting, Smart Connect now sends a few small requests through Tor. If almost none of them is answered, it says so in the log and moves on to the next strategy, such as bridges, and that way is no longer tried first on this network. If no other strategy is left, it keeps the connection and warns that it may be very slow.
- **The log no longer shows your full IP address.** The line "Smart Connect: detected direct IP" printed the whole address. It is now shortened like the other lines, for example 151.238.x.x.
- **Short bridge lists are checked too.** With fewer than four bridges, OnionHop handed them to Tor untested, and when none of them could be reached, Tor only retried until the attempt timed out. OnionHop now tests them first and still uses all of them, and when none answers, the log says so and what to try instead.
- **A pinned exit relay is named in the log.** A relay saved under Settings, Advanced, "Manual Exit Node Fingerprint", for example with the button on the Relays page, overrides the exit location on Home. The connect log now says so, and that nothing connects while that relay is offline when "Strict manual exit fingerprint" is on.

Additions
- **Text size.** Settings, Appearance has a new "Text size" setting: 100%, 115%, 130% or 150%. It makes all text in OnionHop larger, not the window. The descriptions under each setting are also a little larger and darker, so they are easier to read.

Updates
- **Tor 0.4.9.17** from Tor Browser 16.0.3 (before: 0.4.9.16), in every package. lyrebird stays at 0.10.0.

## v3.12 (2026-11-19)

Fixes
- **Linux: TUN mode works with ufw and firewalld (#97).** With the Mixed and System TUN stacks the tunnel hands connections to the system through its own network interface, and a firewall that drops incoming traffic by default drops them there: names resolved, but nothing loaded. On Linux OnionHop now uses the gVisor stack unless you choose another, which handles connections inside the tunnel and never meets the firewall. A "Mixed" setting saved under the old default is switched once. The command line version takes `--tun-stack gvisor|mixed|system`, and when the tunnel check cannot get through with Mixed or System, the log says what to do.
- **ArtiHop uses the Exit Location.** With the ArtiHop engine every location setting was ignored, so an exit country you picked had no effect. ArtiHop 0.3 only uses exit relays in the chosen country, in its 2-hop mode as well, and the country can be changed while connected. An entry location and pinned relays, which ArtiHop cannot apply, are now named in the log, and the engine's description in Settings says what applies: bridges mean 3 hops, and an upstream proxy means the Classic engine.

Additions
- **The window opens where it was.** OnionHop remembers the position and size of its window and whether it was maximized. If the screen it was on is gone, it opens centered with the size it had.

Windows
- **The Windows downloads are signed.** The installer, the CLI installer, their uninstallers and OnionHop's own programs carry a signature of Rana GmbH, the company behind OnionHop. When Windows asks for administrator rights it names Rana GmbH as the verified publisher instead of "Unknown publisher", and under Properties, Digital Signatures you can check that a download is the original. All four Windows downloads are now built and signed on GitHub's runners, not on a developer's computer. Tor, sing-box, Xray and the transports in the package stay as their projects ship them.

Updates
- **sing-box 1.14.4 and Xray 26.11.9** as tunnel cores (before: 1.13.13 and 26.3.27). The gVisor stack is part of sing-box and is updated with it.
- **Tor 0.4.9.16 and lyrebird 0.10.0** from Tor Browser 16.0.1 (before: 0.4.9.14 and 0.8.1), in every package; webtunnel 0.0.7 and Snowflake 2.15.4.
- **ArtiHop 0.3.0 and Arti 2.8.0** (before: ArtiHop 0.2.0 and Arti 2.7.0).
- Avalonia 11.3.23 and the other libraries at their current patch versions.

## v3.11.1 (2026-11-16)

Fixes
- **Tor-only mode turns on in the default install folder (#96).** For a program in a folder with a space, such as the default "OnionHop V3", OnionHop also added a Windows Firewall rule for the program's short 8.3 path, and Windows Firewall refuses those under the user folder ("The parameter is incorrect"). So Tor-only mode could not be turned on. Rules now name only the full path, which also covers Tor's transports when they are started through their short path.
- **TUN mode waits long enough for the tunnel.** Without administrator rights, OnionHop has a helper start the tunnel and set DNS, and gave each of those steps 30 seconds. On slower or busy computers that was too short: the connect failed with "Unable to start elevated VPN helper: Unknown error" while the tunnel was still coming up. Starting the tunnel now gets 2 minutes and the DNS and kill switch steps 90 seconds, and a failure says why: the permission prompt was declined, the helper did not start, or it did not answer in time.
- **Custom bridges keep their own transports.** With Bridge source "Custom list" and Bridge type "Automatic", custom bridge lines without a transport name were used as Snowflake bridges in the first attempt. They are now plain bridges, or obfs4, webtunnel or Snowflake bridges when their parameters show it (cert=, ver= or ice=).

## v3.11 (2026-11-10)

Fixes
- **The exit location list is complete where Onionoo is blocked.** OnionHop gets the countries with Tor relays from the Tor Project's Onionoo service, which is on torproject.org and blocked in Russia, Iran, China and elsewhere. There the Exit Location list showed only 8 countries, after a 30-second wait, the Relays page stayed empty, and the first connect after starting OnionHop waited up to 30 seconds for the same lookup. The country list now comes with the app, both lists load through Tor once you are connected, and connecting no longer waits for them.

Windows
- **Tor-only mode (#94).** A new switch under Settings, Privacy & Security blocks every connection that does not go through Tor, also while OnionHop is disconnected or closed and after a restart, until you turn it off again. It works through Windows Firewall: the outbound default becomes block, and only Tor, its transports, the tunnel in TUN mode and OnionHop itself are let out. Other programs' outbound exceptions are turned off while it is on and come back afterwards, and devices on your local network stay reachable. Split tunneling and routes that bypass Tor are not used while it is on, and uninstalling OnionHop turns it off. The command line version has `tor-only on|off|status`, in a terminal started as Administrator.

Linux
- **The desktop app for 64-bit ARM (#95).** Linux on ARM desktops and laptops gets its own AppImage, `OnionHop-aarch64.AppImage`, with Tor and its transports built for ARM like the ARM command line version. Each AppImage is now also started on a machine of its architecture before release.

## v3.10.1 (2026-11-08)

Fixes
- **Tor starts with a long SNI list (#93).** OnionHop wrote every custom SNI host into each Snowflake bridge line. With a list like the one "Request SNI" fetches for Iran (56 hosts), a line got longer than the 510 bytes of settings Tor accepts per bridge, and Tor then refused the whole configuration, so nothing connected. Each Snowflake line now gets a random share of the hosts that fits, and a bridge line that is still too long is skipped with a note in the log instead of stopping Tor.
- **Updates now update Tor and the transports.** OnionHop runs Tor, its transports, sing-box and Xray from a copy in your user folder, and copied a file there only when it was missing. An update never replaced them, so you kept running the versions of your first install. Files that differ from the ones that come with the app are now replaced when you connect.
- **Sites routed around Tor keep loading when Tor stalls (#92).** In TUN mode every DNS lookup went through Tor, also for the domains and site categories set to bypass it, so when Tor stalled on a censored network those sites stopped loading too. Their lookups now go to your network's own DNS server, and everything else still resolves through Tor. Countries are matched by IP address, which is only known after the lookup, so they still resolve through Tor.
- **Every package ships Tor 0.4.9.14.** The packages came with different versions of Tor, from 0.4.9.5 in the macOS app to whatever Tor Browser had just released in the Windows portable zip. All now bundle Tor 0.4.9.14 and lyrebird 0.8.1 from Tor Browser 15.0.26, and with the fix above, existing installs get them too.

## v3.10 (2026-10-29)

Fixes
- **The exit IP shows up on slow connections.** The lookup right after connecting had one 18-second try, and over a slow bridge the IP then showed as `--.--.--.--` for the whole session. It is now tried again in the background.
- **The Scanner page works in short windows.** Its results list got whatever height the scan settings left, often none at all. The page now scrolls, and the list keeps a usable height.
- **Every package ships the same sing-box.** The Windows portable zip and the macOS DMGs took whatever sing-box was newest when they were built, instead of the version OnionHop's tunnel settings are tested with, and the Linux and macOS CLI were a version behind. All now bundle sing-box 1.13.13, and the build checks the sing-box and Xray downloads against pinned checksums.
- **The Snowflake proxy's traffic numbers show correctly on Windows (#91).** snowflake-proxy writes its traffic with arrows (↓ ↑) that OnionHop read in the Windows code page, which turned them into "鈫?" on Chinese Windows and into other garbage elsewhere. The output of the transport and tunnel programs is now read as the UTF-8 they write.
- **A timed-out attempt says where it stopped (#89).** Instead of "Connection canceled or timed out.", a timeout names the step Tor had reached and what that means, for example "Timed out at 5% (Connecting to a relay): no connection to a bridge or relay got through", along with how many connections the transport reported failing.
- **The CLI starts on a fresh Linux account.** Where `~/.config` did not exist yet, as for the service user in the README's systemd example, OnionHop got an empty path for its data folders, so the CLI crashed at startup or wrote its data into the working directory. The folders are now created when missing.
- **The Linux CLI package works for every user.** Tor, its libraries and its geoip files came out of the Tor Project's bundle readable by their owner only, so the CLI could not start Tor when one user unpacked the package and another ran it, as in the README's systemd setup (unpacked with sudo, run as a service user).

Smart Connect
- **Checks every route before connecting, all at once.** In censored countries Smart Connect first checks which routes answer. It checked them one after another, so on a slow network often only the first got checked in time, and it skipped Snowflake, meek, conjure and dnstt entirely, the routes that matter most where censorship is heaviest. All routes are now checked side by side. For those four it tests a real TLS connection to the domain fronts, Amazon SQS queue or DNS resolver they actually connect to, using Tor's lines for your country, since censors block these by name. Routes where nothing answers are tried last.
- **The command line version works like the app (#89).** It took Smart Connect's bare plan and remembered nothing, so on every connect it spent a minute or more on routes that had just failed before reaching the one that works on that network. It now runs the same reachability check as the app, tries what failed there recently last and what worked there before first, and remembers how each attempt went.
- **Tells your networks apart where the address lookups are blocked (#89).** Smart Connect remembers what works per network, keyed on your public address. Where the lookups for that address are blocked, every network in the country shared one memory. It now goes by the router your computer connects through instead, so a home connection and a phone's hotspot keep separate memories. The CLI's `plan` shows what results are remembered under.

Linux
- **TUN mode without running OnionHop as root (#90).** TUN/VPN mode told you to relaunch the whole app with sudo, which separates the settings from your user and leaves root-owned files behind. OnionHop now asks for your password through polkit (`pkexec`) when the tunnel starts, as the macOS app does, and runs only the tunnel as root. This works in the CLI too. The kill switch and the system DNS settings still need OnionHop itself to run as root.

CLI
- **Builds for ARM Linux (#89).** The CLI is now also published for 64-bit ARM (`linux-arm64`) and 32-bit ARMv7 (`linux-arm`), for example for a Raspberry Pi that shares Tor with its network. The Tor Project publishes no stable Linux ARM build of Tor, so for these Tor and its transports are built from source.
- **Shares Tor with your network: `connect --lan on`.** The SOCKS and HTTP proxy then listen on every network interface instead of only this computer, and the CLI lists the addresses other devices can use.
- **Or on one interface: `--lan-interface wlan0`.** On a router, sharing on every interface includes the side facing the internet. This shares the proxy only on the interface you name, such as the router's LAN side.
- **`--bridge-type` counts with Smart Connect on.** Smart Connect built its own list and ignored it. The chosen bridge type is now tried first, with Smart Connect's plan as the fallback, and `plan` shows the order connect will really use.
- **Says how each attempt went.** Each failed attempt is reported with its time and reason, the connect with the route that worked and how long it took, also in startup.log.
- **`--sni host1,host2`** sets the fronts used by the chosen snowflake, meek or webtunnel bridges, like the custom SNI hosts in the app.
- **`--help` and `-h` work.** They answered "Unknown command".
- **Stops cleanly when a service manager stops it.** SIGTERM (systemd, Docker, `kill`) and SIGHUP (a closed SSH session) ended the CLI on the spot without disconnecting, which left Tor running after a plain `kill`. Both now disconnect and stop Tor first, like Ctrl+C. The README shows how to run the CLI as a systemd service.
- **Readable logs when the output is not a terminal.** Under systemd or in a log file, the progress spinner wrote a new copy of its line many times a second. It now writes the step once.
- **Starts without libicu.** .NET refused to start on systems without the libicu package, which minimal installs often lack. The CLI no longer needs it, and `json on` output now writes numbers the same way in every language, where the `plan` score used to get a decimal comma.

## v3.9 (2026-10-14)

Fixes
- **Tor stops when OnionHop exits (#87).** Closing OnionHop while connected could leave tor.exe running in the background with its SOCKS port open: a failure while shutting down the Discord status skipped the cleanup that stops Tor, and ending OnionHop from Task Manager or a crash never ran it at all. Tor now stops first on exit, and on Windows the engines (Tor, Arti, ArtiHop and their bridge transports) are tied to OnionHop, so Windows ends them along with it however it exits.
- **webtunnel bridges work with an upstream proxy (#88).** The webtunnel transport program cannot use an upstream proxy, so Tor dropped it and the connect failed. With an upstream proxy set, webtunnel now runs through lyrebird, which can.
- **The page scrollbars show again.** Since the end of May, the scrollbar of Home, Settings and About sat just outside the area those pages were allowed to draw in, so it was cut off completely. On a smaller screen the lower part of Settings could then only be reached with a mouse wheel (user report). The scrollbar now shows at the window's edge again (on the left in right-to-left languages), with its arrow buttons.
- **Pages scroll with the keyboard.** Page Up and Page Down scroll the current page wherever focus is, even in the menu. After a click on the page's background, the arrow keys, Home and End scroll it too, instead of moving through the menu.
- **Snowflake works with the AMP cache.** Turning on "AMP cache" (and Smart Connect, which forced it in China, Iran and Turkmenistan) kept Snowflake's usual CDN77 route and only added the AMP cache, a combination its broker rejects, so Snowflake never connected that way. AMP lines now use the route that works with it, fronted through Google like Tor's own AMP lines.
- **Bridge downloads no longer eat a whole Smart Connect attempt.** On a network that silently drops the bridge sources, fetching bridges could use up an attempt's time before Tor even started. Fetching now gives up after 12 seconds (30 outside Smart Connect) and uses the saved bridges instead.

Smart Connect
- **Follows Tor's own advice for censored countries.** For the countries Tor itself curates (China, Iran, Russia, Turkmenistan, Belarus, Myanmar, Egypt, Hong Kong), Smart Connect now tries the transports in the order Tor recommends there and uses the bridge lines Tor ships for them, such as Snowflake with the domain fronts that get through in that country, an Amazon SQS rendezvous for China and the AMP cache for Turkmenistan. These are the settings behind Tor Browser's Connection Assist. A copy ships with the app, since Tor's site is blocked in those countries, and it is refreshed through Tor after connecting.
- **Asks Tor for bridges meant for your country.** obfs4 and webtunnel bridges are requested from Tor's bridge service for the detected country first, the way Tor Browser does, then topped up with the OnionHop collector's tested bridges. Bridges handed out that way are less likely to be on the public lists that censors block.
- **Plans in seconds on networks that block lookups.** Finding the address and country ran one lookup after another, each waiting up to 30 seconds where it was blocked, so "analyzing the network" could take minutes before the first attempt. The lookups now run side by side and give up after 8 seconds.
- **Routes that are slow but working get the time they need.** Each attempt has a short budget so that blocked routes fail fast, but routes that were getting through slowly were cut off too, typically Snowflake fetching Tor's directory over a throttled network, and Smart Connect moved on to worse options. Once Tor has completed a handshake through a route, the attempt now continues as long as it keeps making progress, up to 4 minutes.
- **Learns what fails on your network.** Smart Connect remembered only the route that last worked; the ones that failed were tried again in the same order on every connect, each costing its full wait. A route that failed on your network is now tried last there for the next two days, and moves back to its usual place as soon as it works again.
- **Knows the country even when it cannot be looked up.** If the lookups are blocked, Smart Connect goes by the country it detected on an earlier connect, or by this computer's time zone, instead of "unknown", which meant trying direct Tor first: exactly what fails where lookups are blocked.
- **Its quick checks only skip routes that are dead.** Before connecting in a censored country, Smart Connect checks which routes answer. It also used to reorder the working ones by how many bridges answered, which pushed obfs4 to the front even where its bridges answer a connection and are cut off right after. Now routes where nothing answers go last and the rest keep Tor's order.
- **The bridge scanner checks Snowflake and meek against the right host.** It tested the address hidden inside the fronted request, which is often blocked, instead of the domain front the transport actually connects to, so working lines could show as unreachable.

## v3.8.6 (2026-10-04)

Fixes
- **The Arti and ArtiHop engines no longer need the Visual C++ Redistributable on Windows.** Both were built against `vcruntime140.dll`, which Windows does not ship and OnionHop did not bundle, so on a PC without the redistributable (common on clean or trimmed Windows 10 installs) the engine could not start at all. Both now have the C runtime built in.
- **Arti engine: a copy left running by a crashed or force-closed session is stopped again.** That leftover keeps Arti's state locked, so the next connect fails until it is gone. OnionHop already cleaned it up for Tor and ArtiHop, but to make sure it only stops its own copy it checks where the program lives, and Arti protects its process from exactly that kind of inspection, so OnionHop always skipped it and the Arti engine stayed broken until a reboot. OnionHop now asks Windows for the program's path in a way Arti allows.
- **Linux: Proxy Mode no longer demands root when Smart Connect is off (#84).** "DNS leak protection", on by default, turns on a system DNS proxy that needs root on Linux. Smart Connect quietly left that out when OnionHop was not root, but with Smart Connect off the same setting made OnionHop refuse to connect, even in local-proxy mode, which never needs root. It now connects and leaves the system's DNS alone, with a note in the log; apps that send host names through the proxy still have them resolved by Tor. TUN mode still asks for root, since it cannot work without it.

Additions
- **LAN sharing addresses on Home (#85).** With LAN access allowed, other devices on your network can use Tor through this computer, but the addresses to give them were nowhere in the app. Home now shows them while connected (SOCKS5 and, where there is one, HTTP), with copy buttons. The address shown is the one your network actually reaches; OnionHop's own tunnel adapter and VM switches are skipped.
- **Arti 2.7.0.** The Arti engine is updated from 2.3.0, and no longer needs a separate `sqlite3.dll`. It is built with a fix for an upstream bug in 2.7.0 that hangs Arti on Windows at 100% CPU while it reads the Tor network directory, so it never finishes starting.
- **ArtiHop 0.2.0, on Arti 2.7.**
  - **New Identity works with ArtiHop.** It used to say to disconnect and reconnect; ArtiHop now switches new connections to fresh circuits on request.
  - **`.onion` sites work through ArtiHop.** It was built without Arti's onion service support, so every `.onion` address failed.
  - **Sites and apps are kept on separate circuits** the way Tor does by default: different SOCKS credentials (Tor Browser uses them per site) or different devices on your LAN never share one. Before, everything going through ArtiHop could share a circuit.
  - **Failing pages fail faster.** A name that does not exist or a refused port used to be retried on three fresh circuits before the error came back; only failures a new circuit can fix are retried now. Apps also get a proper "host not found" or "connection refused" instead of a generic failure.
  - **The connect bar moves while ArtiHop starts.** It used to sit still until ArtiHop was fully up; it now follows ArtiHop's startup, with what it is doing (fetching the consensus, certificates, relay descriptors) in the status.
  - Faster relaying (larger buffers, no Nagle delay on small writes), and a client that never finishes the SOCKS handshake is dropped after 30 seconds instead of holding a connection forever. Sites that do not exist or refuse the connection no longer fill the log with warnings.

## v3.8.5 (2026-10-02)

Fixes
- **Home: the IP is big again and the buttons are back in a row.** In 3.8.3 the IP shrank to small text in a line of facts and the buttons moved into a column, which testers found awkward to use. The IP now has its own panel on the right in large type, with the copy button, uptime, exit and the tunnel check, and Connect/Disconnect, New Identity and Refresh IP sit in a row under the status again, like before 3.8.3. What the status says stays the 3.8.3 way, so it still reflects whether you are actually protected rather than the last message. In a narrow window the IP panel moves under the status instead of squeezing it (tester report).

## v3.8.4 (2026-09-30)

Fixes
- **Linux: the window buttons no longer show as empty boxes.** Minimize, maximize and close were drawn with an icon font that only exists on Windows, so on Linux they came out as three "missing glyph" boxes (spotted in the AppImage catalog's screenshot). Outside Windows they are now drawn as vector icons; Windows keeps its native ones.
- **The status on Home shrinks to fit instead of being cut off.** In a small window, or with a long translation, it read "Discon...".
- **The Proxy Mode hints no longer mention Windows on Linux and macOS.** They now talk about the system proxy settings.
- **Background lookups no longer take over Home's Latest line.** Refreshing the public relay list or looking up your IP fails harmlessly when you are offline, but it showed up in red as the headline event. It is still in Logs.
- **The repository's LICENSE now holds the full GPL-3.0 text.** It only contained the short "version 3 or later" notice, so GitHub, and with it the AppImage catalog, could not tell which license OnionHop uses. The notice moved to the README.

Additions
- **The AppImage can update itself.** It now carries update information for AppImageUpdate and similar tools, with a `.zsync` file published next to it in each release, so an update only downloads the parts that changed. It is also built with the static AppImage runtime, so it no longer needs libfuse2 installed.

## v3.8.3 (2026-09-29)

Fixes
- **TUN/VPN mode now checks that the tunnel is really carrying your traffic, and says so plainly when it isn't (#83).** The IP on Home was always fetched through Tor's own SOCKS port, so it showed a Tor exit whenever Tor was running, even if the tunnel was carrying nothing at all. A user saw "all traffic via Tor" next to a Tor IP while their browser reported their real one. Full-tunnel sessions now also make a fresh connection the way any other program would, and compare its public IP with the one seen before connecting. If it comes out with your real address, Home turns red with "Not protected" and explains what to do, instead of a green shield. When the check passes, Home shows "Tunnel verified". If you have routing rules that send some sites, countries or categories around Tor, a direct answer may simply be one of them, so it is logged as inconclusive rather than raising the alarm.
- **On connect, TUN/VPN mode now warns that programs already online can keep their old connections outside Tor until they reconnect.** Windows keeps a connection on the network interface it started on, and browsers hold connections to sites open for minutes, so reloading an IP-check page right after connecting can show your real address even though everything new goes through the tunnel. Restart the browser after connecting (#83).
- **Logs no longer contain your full real IP address.** The direct IP check wrote it into the app log, and people are asked to paste those logs into public GitHub issues. It is now shortened to the network part (for example `91.236.x.x`), which is still enough to debug with.
- **The bridge "last updated" time no longer shows a Solar Hijri date in an English interface.** It used a fixed ISO date pattern with the system's culture, so on Persian-locale Windows the year came out as 1405. It now always uses the Gregorian calendar the pattern implies.
- **Proxy Mode now notices when something resets the system proxy, and puts it back.** Proxy Mode protects traffic only while the Windows proxy setting actually points at Tor, but "applied" was tracked as an in-memory flag and never re-checked. So when Windows, another VPN, a cleanup tool or a browser reset that setting mid-session, nothing noticed: the System proxy toggle still read ON, the app still showed a Tor IP, and traffic was going out directly with your real IP. The only fix people found was turning the toggle off and on again. It is now re-checked every 15 seconds while connected and restored if it was switched off or left pointing at a previous session's ports, with a log line saying it happened so you know traffic was exposed in the meantime. A proxy belonging to another program is never overwritten; that case is reported instead, because only you can decide which one should win (tester report).
- **The kill switch no longer switches itself off seconds after it fires.** When the tunnel died with the kill switch on, OnionHop blocked all traffic and then went straight into its normal automatic disconnect, which removed the block again. Traffic went back out on your real connection without you doing anything, which is the one thing a kill switch exists to prevent. The block now stays until you decide to end it: press **Restore internet** on Home, or connect again. It also fires when Tor or Arti stops unexpectedly, not only the tunnel. It is still there, and still shown, if you restart OnionHop, and Home now says plainly that traffic is blocked instead of showing "Disconnected".
- **The kill switch can be turned on again.** Its switch lived on the V2 Home page and was lost in the V3 redesign while the setting kept working: anyone who had it on kept it without being able to see it, and nobody else could turn it on. It is back under Settings, Advanced, TUN engine.
- **Downloaded Tor and tunnel components are checked before they are used.** They run with administrator rights and used to be run straight from whatever the download returned. sing-box, xray and wintun are now checked against SHA-256 hashes pinned in the app, and the Tor Expert Bundle against the checksum the Tor Project publishes next to it. A download that does not match is deleted and never run. The tunnel cores are also pinned to the versions OnionHop ships and is tested with, instead of whatever was newest on GitHub, and xray is picked by its exact file name: the old keyword match also fitted the checksum file and the ARM64 build, and only the order GitHub happened to list files in picked the right one. These downloads only happen when a bundled component is missing.
- **Logs no longer contain your plain bridges or your Windows account name.** Plain (vanilla) bridge lines were written to the log in full, and paths in the log include your user folder, which is usually named after you. People are asked to paste these logs into public issues. Bridges are now logged as their address only, and your user folder shows as `%USERPROFILE%`.
- **Switches that don't apply now look it.** A disabled switch looked exactly like a working one, so in full-tunnel mode the split-tunneling switches read "on" and ignored every click. They are now faded when they cannot be changed. "Block UDP traffic" only ever did anything with split tunneling (full tunnel never lets UDP out), so it is now only available there, and its description says so.
- **Onion services section fixes.** The fields for a new service now have labels: three of the four start with a value, and a placeholder disappears as soon as there is one, so the row read "80, 127.0.0.1, 80" with nothing saying which port was which. Each service's on/off button is now a switch, the empty status line under the form no longer takes up space, and its messages ("Not published yet", "Added", invalid port) are translated instead of always English.
- **Settings fixes.** The Bridge type list could come up empty. TUN stack and Route all web traffic showed other settings' descriptions. Appearance, relay refresh and update channel described working features as coming later ("in future iterations"). The connection timeout explanation was squeezed into its text box and cut off after a few words. The Snowflake volunteer section told people to build the proxy with a developer script, although it ships with the app.
- **Translations.** 22 settings that were still English in every other language are translated. German and French texts that had lost their umlauts and accents ("fuer", "bibliotheque") are fixed, and a stray Devanagari letter inside a Kurdish word is gone. New tests fail the build if a string file defines a key twice, changes a `{0}` placeholder or mixes in letters from the wrong script.
- **Home's Latest line no longer shows "Disconnected" in green.** It picked the colour by looking for the word "connected", which "disconnected" contains.


Additions
- **Redesigned Home page (#73).** The status now answers one question, "am I protected", in a word or two ("Connected", "Connecting…", "Disconnected", "Not protected") with one plain sentence underneath, instead of the same long message printed twice. That sentence is worked out from what is actually happening, so it can no longer contradict the controls: previously, switching the system proxy on after connecting left the button reading "System Proxy: ON" next to a headline saying the system proxy was off, and any passing event such as "Tor bridge data updated." could replace the status outright.
  - While connecting, the status shows Tor's live bootstrap progress, and a new **Latest** line under the status card shows the most recent meaningful event (a failed connect shows up in red) with a shortcut to Logs.
  - The **Mode** choice now explains itself where you make it: Proxy Mode only covers apps that follow the Windows proxy settings, TUN/VPN mode covers every app. It is locked during a session, since a change would only apply on the next connect anyway.
  - The **System proxy** switch sits with the mode it belongs to and only appears where it does anything.
  - The oversized download and upload bars are replaced by four compact figures: downloaded, uploaded, circuits built and identity changes, with live speeds under the first two.
  - Tor engine and bridge source were duplicates of Settings and are now only there. **Update bridges** and the last-update time moved to Settings, Bridges. A **More settings** link on Home goes straight there.

## v3.8.2 (2026-08-21)

Fixes
- **Disconnecting no longer freezes the window.** Tearing a session down blocks for a while: it kills the tunnel core and waits on it, removes routes, proxy settings and DNS rules by spawning helper processes, then stops Tor and waits on that too. All of that ran before the first await, so it executed on whichever thread called Disconnect, which was the UI thread, and the window locked up for seconds every time. None of it needs the UI thread, so it now runs on the thread pool and the window stays responsive while stopping (tester report).

Additions
- **Accent colour can now follow Windows.** New "Follow Windows" option under Accent color: OnionHop drops its own accent override and uses the accent you picked in Windows Settings, including when you change it while the app is running. The four built-in accents are unchanged (feature request).

## v3.8.1 (2026-08-21)

Additions
- **"Copy all" on the saved bridges and SNI page.** The per-row Copy button is fine for one entry and useless for a library of fifty, which is exactly when you want the whole set on the clipboard to paste somewhere else. It sits next to "Clear all", copies every saved line in the order shown, one per line, and honours the clipboard auto-clear setting the same way the per-row button does (tester request).

## v3.8 (2026-08-16)

Fixes
- **Hybrid (split tunnelling) mode no longer leaks the DNS of the apps you route through Tor.** The tunnel's DNS section carried no rules at all, so every process resolved through the direct resolver: an app you had put on the Tor list took Tor for its traffic, but the lookup that preceded it went straight out, handing your ISP and that resolver the domain of everything that app visited. Lookups now follow the traffic. Apps routed through Tor resolve over Tor (DNS-over-HTTPS through the circuit, with its own bootstrap lookup also sent through Tor so that cannot leak either), and apps you deliberately left direct keep the fast direct resolver. With "Route all web traffic through Tor" on, everything not explicitly bypassed resolves over Tor too. Full-tunnel mode already sent every lookup through Tor and is unchanged.
- Reported after 3.7.12 as an IP and DNS leak. To be clear about what did and did not change: this was **not** a 3.7.12 regression, the behaviour dates back much further, but it was a real weakness and the report was right to flag it.

Additions
- **Hybrid routing now says what it does when you connect.** Proxy Mode has carried a privacy notice for a while; hybrid had none, so running a leak test in a browser you had not added to the Tor list showed your real IP and your own resolver with nothing to explain why. The log now states plainly that only listed apps use Tor, that everything else connects directly with your real IP, and that full-tunnel mode is the option if you want a single result with no direct traffic at all.

## v3.7.12 (2026-08-15)

Additions
- **Onion services: publish your own `.onion` address** (Settings, Network tab). Point it at something on this machine or your local network, a camera, a NAS, a web app, and it becomes reachable over Tor from anywhere. No port forwarding, no static IP, no DynDNS, it works behind CGNAT, and the device is never exposed to the open internet where scanners find it. The address is assigned on the first connect and stays the same from then on, because OnionHop keeps the key that produces it. On Windows that key is encrypted at rest with DPAPI; on Linux and macOS there is no keystore backend yet, so it is stored in plaintext in a file restricted to your user account. Requested in #77 for reaching IP cameras remotely.
  - Note the trade-off before you publish something: the address is unguessable, but anyone who has it reaches the device directly, so from that point the device's own password is the only thing protecting it. Give it a strong one and treat the address as a secret. This matters most for IP cameras, which are the most common category of device found running default credentials.
  - Requires the classic Tor engine, which is the default. Arti and ArtiHop do not expose the control port this uses.

## v3.7.11 (2026-08-15)

Fixes
- The IPv6 tunnel fallback added in 3.7.10 now also covers the case where the tunnel fails immediately at startup (#81). It previously only recovered when the tunnel died after the connection was already up, so machines where the core refuses to start at all ("set ipv6 address: Element not found" within the first second) still saw the connect fail. The tunnel config is now retried once with the IPv6 address stripped, whichever core wrote it.
- Hybrid (split tunnelling) mode no longer blocks UDP for apps you kept direct. "Block UDP traffic" exists because Tor cannot carry UDP, so UDP from a Tor-routed app would silently escape the tunnel, but it was applied to everything rather than just those apps. An app you deliberately left direct never touches Tor, so blocking its UDP protected nothing and broke QUIC (HTTP/3), which is what YouTube and similar sites use: routing a torrent client through Tor while keeping the browser direct left the browser unable to load YouTube. The block is now scoped to the apps actually routed through Tor. Full-tunnel mode is unchanged, and when "Route all web traffic through Tor" is on, QUIC is still blocked so browsers cannot use HTTP/3 to route around it.

Additions
- The scanner's text boxes now have a proper right-click menu with Cut, Copy, Paste, **Delete** and Select all, in your own language. The stock menu had no Delete, so clearing a pasted bridge list meant selecting it and reaching for the keyboard; Select all followed by Delete now does it entirely from the menu (tester request). It applies to the bridge list, the SNI domain list, and the SNI host and range boxes, and to the multi-line boxes in Settings: the custom bridge list, the bypass and block routing rules, the country lists and the site-category lists.
- New setting, **Disable IPv6 in the tunnel** (Settings, under Strict route). OnionHop already retries without IPv6 by itself when the tunnel is refused an IPv6 address, so this is for anyone who hits that every time and would rather skip the failed attempt outright. Requested by a reporter on #81 who had the equivalent toggle in v2.
- When the tunnel is refused an IPv6 address, the log now points at the usual Windows cause. A reporter traced their failure to a `DisabledComponents` override under the IPv6 service key: a stock Windows install does not define that value at all, and once something writes it, Windows can leave IPv6 half-broken *even when it is set to 0*, the value that nominally means "fully enabled". That is why no IPv6 availability check catches this - every API reports IPv6 as working right up to the point where the adapter is assigned an address. Deleting the value and rebooting fixed it for them. OnionHop only reads it and tells you; it will not change a machine-wide network setting on your behalf (#81).

## v3.7.10 (2026-08-07)

Fixes
- TUN/VPN mode now recovers when Windows refuses to give the tunnel adapter an IPv6 address, instead of dropping the connection (#81). Some machines reject that assignment for a freshly created tunnel adapter even though IPv6 works normally on their other adapters, so checking whether IPv6 is enabled was not enough: what matters is that the assignment actually failed. When it does, the tunnel is now rebuilt without IPv6 and the session carries on, rather than tearing down a connection whose Tor side is already up. Nothing is lost, since the IPv6 half never came up in the first place.

## v3.7.9 (2026-08-06)

Fixes
- Fixed TUN/VPN mode failing to start on systems where IPv6 is turned off (#81). The tunnel adapter was always given an IPv6 address as well as an IPv4 one, and with the IPv6 stack disabled Windows rejects that ("set ipv6 address: Element not found"), which made sing-box abort the whole tunnel a couple of seconds after Tor had already connected. Proxy Mode was unaffected, which is why it appeared to be the only working mode. The tunnel is now built IPv4-only on those systems, which carries no cost: with IPv6 disabled there is no IPv6 traffic to route.
- Fixed the app getting stuck on "... stopped unexpectedly. Disconnecting..." when Tor or the VPN tunnel died on its own, leaving the only way out a manual click on Disconnect (#81). The crash handlers call the same disconnect path the Disconnect button uses, and that path deliberately ignores requests made while a connection is still being established - a guard meant to stop a user interrupting the connect sequence, which also silently swallowed these. The connecting flag is now cleared as soon as the connection is up rather than after the follow-up work, and the crash handlers are no longer subject to that guard.

## v3.7.8 (2026-08-05)

Fixes
- Scanner: the Workers, Timeout and Port boxes no longer cut off their values. They used fixed widths, so once the up/down buttons took their share there was too little room left for the number - the Port box in particular could show only a sliver of a value like 443, and larger system font or display scaling made it worse. They now size to fit their contents (#79).
- Upstream proxy: traffic to the proxy itself is now kept out of the TUN tunnel. A proxy on a LAN or public address would otherwise have its connection routed through Tor, which was in turn trying to reach the network through that same proxy, so the two deadlocked and the connection never came up (#80). The proxy endpoint is now routed directly, the same way Tor's own traffic already was.
- Upstream proxy: connecting in TUN/VPN mode with a proxy running on your own machine now logs a clear explanation. Full-tunnel mode deliberately routes every program except Tor's own through the tunnel, which includes that local proxy, so its traffic ends up going through Tor while Tor is trying to leave through it. The log now says so and points to Proxy Mode, or Hybrid routing with the proxy application added to the split-tunnelling bypass list (#80).

## v3.7.7 (2026-08-01)

Fixes
- Fixed the Logs page exporting (or copying) an incomplete log. The exported text was taken from the list the page maintains as lines stream in, which deliberately stops updating while the log is paused and is rebuilt when the buffer is trimmed, so an export could write an older snapshot: with "All" selected users could get only the earlier entries and had to switch to the Warning filter and copy the newer lines out by hand. Export and Copy now build their text from the log as it stands at that moment, with the current level and search filter applied.

## v3.7.6 (2026-07-26)

Fixes
- Fixed saved bridges showing the wrong transport in the library. The scanner saved every entry with whatever the transport dropdown was set to, so scanning a pasted custom list (or "All") stored the wrong type - for example vanilla bridges appearing as "obfs4" in Saved bridges & SNI, even though the scan results grid showed them correctly. Each entry now records its own transport, parsed from the bridge line itself.

## v3.7.5 (2026-07-14)

Fixes
- The pre-connect bridge scan now verifies obfs4 bridges with a real obfs4 handshake, not just a TCP connect. obfs4 cannot be probed without doing the handshake, so a TCP-reachable bridge can still be dead or blocked at the obfs4 layer; those used to be handed to Tor and produced a wall of "general SOCKS server failure" warnings and a long pause before connecting. The app now drives the bundled obfs4 client to complete the handshake and drops the ones that fail before Tor sees them, so connecting is faster and the log is far quieter (#74). If the check cannot run or nearly everything fails (e.g. the whole set is blocked from your network), it safely falls back to the previous TCP-reachable set.
- Fixed "connected but no websites load" (browser shows ERR_PROXY_CONNECTION_FAILED) in TUN/VPN mode on Windows. If an earlier session crashed or was force-closed while the system proxy was applied, Windows kept that proxy enabled, pointing browsers at a port from that session; since ports are picked per session, later sessions had no listener there, and TUN mode never corrected it (Proxy Mode masked it by re-applying live ports). The app now detects a leftover proxy matching its own written shape at connect time and clears it, and in TUN mode it logs a clear note when some other system proxy is enabled (the tunnel needs no proxy at all). Third-party proxy settings are never touched.

## v3.7.4 (2026-07-13)

Fixes
- On macOS and Linux, the bridge transport helpers (lyrebird / webtunnel-client) now run from a stable per-user cache directory (`~/Library/Caches/onionhop-pt` on macOS, `~/.cache/onionhop-pt` on Linux) instead of the system temp directory. Per-app firewalls like Little Snitch identify a process by its executable path, so a helper running from the periodically-purged temp dir never got a durable allow rule and could be silently denied without ever prompting - which made every bridge fail with "general SOCKS server failure" even with an "allow all" rule for OnionHop itself (#74). With a stable path the firewall can prompt once and remember the answer, the same way it does for Tor Browser's bundled lyrebird. The stale-transport cleanup at connect time now also covers helpers running from that directory.

## v3.7.3 (2026-07-12)

Fixes
- When a bridged connect fails after the scan found bridges reachable but the transport could not connect to any of them, the log now points at the likely cause: a firewall or security tool blocking OnionHop's transport helper (lyrebird / webtunnel-client), or bridges that are dead at the protocol layer. Previously this looked like an unexplained wall of "general SOCKS server failure" (#74).

## v3.7.2 (2026-07-11)

Fixes
- The bridge scanner now verifies webtunnel bridges with a real handshake (a WebSocket upgrade to the bridge's own endpoint, which must return 101) instead of only checking that its CDN front answered on 443. A dead webtunnel bridge whose front is still up is now correctly reported as unreachable, so scanning a webtunnel list no longer marks bridges as working when Tor cannot actually connect through them (#74).
- When a bridge transport fails to start, the log now shows why. Tor only reported an opaque "Managed proxy ... terminated with status code 2" when a pluggable transport (lyrebird for obfs4/snowflake, or webtunnel-client) could not run on the system, which hid the real cause. The app now preflights each transport binary and logs the actual reason (a crash, a wrong-architecture binary, a missing execute bit, and so on), so an "obfs4/snowflake connect but immediately fail" problem is diagnosable instead of opaque (#74).

## v3.7.1 (2026-07-10)

Additions
- Saved-bridges library: each saved entry now has a "Copy" button next to Apply/Delete that copies just that bridge line or SNI host to the clipboard, so you can paste it into the bridge or SNI scanner and rescan it without having to apply it first.

## v3.7 (2026-07-09)

Fixes
- Fixed Snowflake failing to start ("Managed proxy ... terminated with status code 2", connection bar stuck) when the AMP-cache rendezvous was enabled (#71). The AMP cache was passed as a `-ampcache` command-line flag to the transport binary, but lyrebird (the bundled Snowflake) rejects that flag and exits immediately. It is now set as an `ampcache=` parameter on the Snowflake bridge line, which lyrebird reads. This mainly affected heavily-censored networks (e.g. Iran) where Smart Connect forces Snowflake AMP.

Additions
- The SNI scanner now matches the bridge scanner's compact layout: a "Custom list" toggle keeps the candidate-domain box collapsed until you turn it on or load/import/request a list, so the controls take less space.
- SNI scanner: added an "Export Working" button to save the working SNI hosts to a text file, and a "Request SNI" button that fetches a per-country SNI candidate list from the OnionHop SNI-lists source (working SNIs are country-specific) and loads it for scanning. A country picker appears when the source is reachable.
- About page: each release in the changelog history now has a "View on GitHub" link that opens that release's page in your browser, and the sources section now lists the new OnionHop SNI Lists source (the per-country lists behind Request SNI).

## v3.6.3 (2026-07-08)

Additions
- The SNI scanner now has a "Load candidates" button that fills the box with a built-in starter list of common CDN/front domains, so you have something to scan without needing to know which domains to try (the SNI equivalent of the bridge scanner's "Load bridges"). You can still edit the list, import your own, or paste more.

## v3.6.2 (2026-07-08)

Additions
- The bridge scanner and SNI scanner gained an "Import file" button to load bridge lines / candidate domains from a text file, and the bridge scanner gained a "Load bridges" button that fetches the selected list into the input without scanning (so you can review or edit it first, then scan).
- The saved-bridges library now shows each entry's ping as a green (or amber, when slow) "✔ ms" badge instead of a plain number.

## v3.6.1 (2026-07-05)

Additions
- The saved-bridges library now shows the ping (latency in ms) of each saved entry, carried over from the scan that saved it.

Fixes
- Fixed the SNI scanner never finding any working host. Every probe failed with an internal ".NET SslStream" error because the certificate-validation callback was set in two places at once, so results always came back "blocked" and the scanner appeared to do nothing. It now completes handshakes and reports reachable SNI hosts correctly.
- The SNI scanner's status messages ("Ready.", "Scanning…", "Enter at least one domain to test.", etc.) are now localized instead of always showing in English.

## v3.6 (2026-07-05)

Additions
- Added an SNI scanner as a subtab of the Scanner page. It finds SNI/front hosts that work on your network via TLS handshakes: Domain mode tests a list of candidate domains as SNI on :443, and Range mode tests a single SNI across an IPv4 CIDR range (bounded). Working hosts can be applied as the app's custom SNI hosts (used by fronted webtunnel/meek/snowflake bridges) or saved to the library.
- Added a saved-bridges library as a subtab of the Scanner page. Bridges found by the bridge scanner and SNI hosts found by the SNI scanner can be saved to a persistent library (JSON in app data), then labelled, re-applied or removed later - previously scan results were lost as soon as the scan finished. The bridge scanner and SNI scanner both gained a "Save to Library" action.
- The Current Bridge tab gained a one-tap copy button on each row (copies just that bridge line) and sortable columns - click Type, Address or Status to sort, click again to reverse; the bridge in use always stays pinned to the top (#69).
- The Current Bridge tab's Copy and Export now focus on the bridge that matters (#56). Copy returns only the bridge(s) Tor is actually using (falling back to bridges seen in use this session, then to all when no live status is available), so you get the working bridge to carry to another device instead of the whole supplemented list. Export writes a CSV with Type, Address, Status, Fingerprint and the raw bridge line.
- Added `scan <type> [count] --use` to the CLI: after probing, the reachable bridges are saved as your custom list and selected as the bridge source, so the next `connect` uses exactly those - the command-line equivalent of the GUI scanner's Apply button. The CLI now also honors saved custom bridges and a saved bridge source on connect.

Fixes
- Fixed the Custom bridge source being ignored when Smart Connect was on (#70). Smart Connect (enabled by default) reset the bridge source to Auto and dropped the custom bridge list while racing its own transports, so a user who selected the Custom source and pasted, say, an obfs4 bridge could end up connected to a webtunnel bridge they never added. Smart Connect now honors an explicit Custom source and uses exactly those bridges.

## v3.5.1 (2026-07-03)

Additions
- Added a "Custom list" bridge source to the Home dropdown (#70). Saved custom bridge lines now apply only when this source is selected; previously a filled custom-bridges box silently overrode whichever source was chosen. Existing setups with saved custom bridges are migrated to the new source once, so nothing changes for them.
- The Current Bridge tab now shows which bridge Tor is actually connected to: a live "In use" badge per bridge (classic tor engine, via the control port), and the last-seen time once a bridge is no longer in use (#69).
- Geo rule-sets (country and domain-category routing) are now cached on disk and refreshed through Tor after connecting (#68). The TUN start references cached lists as local files, so once fetched they work with no dependency on raw.githubusercontent.com - which is blocked exactly where these rules matter most. A rule-set that cannot be verified or downloaded is skipped for that connection instead of breaking it, and applies automatically on a later connect.

## v3.5 (2026-07-02)

Additions
- Added a macOS CLI: CI now builds self-contained OnionHopCLI tarballs for Apple Silicon (arm64) and Intel (x64) Macs with a universal native runtime (tor, pluggable transports incl. webtunnel/dnstt, sing-box, xray, ArtiHop, snowflake proxy), matching the Linux CLI packaging.

Fixes
- Fixed the desktop window opening larger than the visible screen on Windows displays scaled above 100 percent, which pushed the title-bar buttons off screen with no way to move the window (#67). The window now clamps its size and minimum size to the current screen's work area and re-centers to stay fully reachable at any DPI.
- Fixed Smart Connect aborting the whole connect as "Canceled" when a network probe merely timed out (#65). HTTP timeouts surface as cancellation exceptions in .NET; those are now treated as probe failures that fall back to the generic connection plan, so connect works on networks where the geolocation/OONI endpoints hang or are blocked.
- Fixed a mistyped or unpublished geosite category (e.g. `ir`) making the sing-box start FATAL and taking down the whole TUN connection (#68). Remote geo rule-sets are now verified before the config is built: plain-name misses are automatically upgraded to SagerNet's `category-` variant when that exists (`ir` -> `category-ir`), and entries that cannot be found upstream are skipped with a warning in the log instead of breaking the start. Unknown country codes in country routing are handled the same way.
- Fixed the Current Bridge tab in Logs squeezing bridge lines through the log-line parser, which sliced the transport name into the Time column (#69). The tab now has its own Type, Address and Details columns, and severity filters (which do not apply to bridges) are hidden there.

## v3.4.5 (2026-06-30)

Additions
- Added country routing for TUN/VPN mode: keep whole countries direct (bypass Tor) or block them by IP, using auto-updating sing-box geoip rule-sets (#55).
- Added domain-category routing for TUN/VPN mode: keep or block whole categories of domains (e.g. `category-ads-all`) using auto-updating sing-box geosite rule-sets (#55).

Fixes
- Fixed Conjure bridges by pointing the transport at `conjure-client` (with its registration URL) instead of `lyrebird`, which does not speak Conjure (#64).
- Added an IPv6 kill switch (ip6tables) so IPv6 traffic is blocked alongside IPv4 in Proxy Mode.
- Fixed Windows admin-helper status probing so persistent-helper connection validation cannot deadlock or hang indefinitely.
- Fixed cancellation handling in dependency and bridge fetch paths.
- Fixed custom vanilla bridge lines so they are not rewritten as a fake `custom` transport.
- Fixed Arti/ArtiHop bridge transport arguments so Conjure and Snowflake launch with their required PT flags.
- Fixed Linux/Windows DNS and Linux kill-switch setup to report failure when system rules are not actually installed.
- Fixed relay, logs, bridge scanner, and custom DoH UI states.

Packaging
- CLI publish now includes optional ArtiHop and Snowflake runtime folders.
- Release workflows run tests before packaging and upload checksum files with release assets.

## v2.4.4 (2026-03-03)

Additions
- Added startup update checks when `Check for updates` is enabled.
- Added a Home header update badge with direct link to the latest OnionHop release page.
- Added EN/DE localization keys for update badge text and tooltip.

Fixes
- Fixed settings autosave threading (`Call from invalid thread`) by marshalling debounced saves back to Avalonia UI thread.
- Improved update detection state handling so turning update checks off clears pending badge state immediately.

Packaging
- Bumped app/CLI/installer versioning to 2.4.4.
- Release assets include GUI and CLI installers plus both portable bundles:
- OnionHop-Setup-2.4.4.exe
- OnionHop-CLI-Setup-2.4.4.exe
- OnionHopV2-Portable-2.4.4-win-x64.zip
- OnionHopCLI-Portable-2.4.4-win-x64.zip

## v2.4.3 (2026-02-23)

Additions
- Added new TUN Engine section in Advanced settings (issue #31) with stack selection, optional MTU, and strict-route control.
- Added localization keys (EN/DE) for the new TUN controls and stack labels.
- Kept the Home card focused on routing controls only for a cleaner default layout.

Fixes
- Reworked HTTP proxy handling for LAN/local clients (issue #28): OnionHop now runs an internal HTTP proxy bridge over Tor SOCKS for better client compatibility.
- HTTP proxy startup now logs explicit status and falls back to SOCKS-only mode if HTTP bridge startup fails.
- Extended settings/connect-option persistence and VPN config generation to include TUN stack/MTU/strict-route options.
- Added test coverage for TUN option parsing/serialization and VPN config output.

Packaging
- Bumped app/CLI/installer versioning to 2.4.3.
- Release assets should include GUI + CLI installers and both portable bundles:
- OnionHop-Setup-2.4.3.exe
- OnionHop-CLI-Setup-2.4.3.exe
- OnionHopV2-Portable-2.4.3-win-x64.zip
- OnionHopCLI-Portable-2.4.3-win-x64.zip

## v2.4.2 (2026-02-23)

Additions
- Added optional LAN proxy access for Tor SOCKS/HTTP listeners (advanced setting, disabled by default).
- Added configurable connection timeout (advanced setting): auto by default, custom seconds, or disable with `0`.
- Added grouping and collapsible sections in Advanced settings for better readability.
- Added localization keys for new advanced controls and manual exit fingerprint labels.

Fixes
- Improved local/manual proxy hint messaging when LAN bind mode is enabled.
- Wired Tor launch arguments to support explicit SOCKS/HTTP bind addresses.
- Updated settings persistence and connect-option plumbing for LAN access + timeout controls.
- Added/updated tests for timeout resolution and settings round-trip coverage.

Packaging
- Bumped app/CLI/installer versioning to 2.4.2.
- Release assets include GUI and CLI installers plus portable bundles:
- OnionHop-Setup-2.4.2.exe
- OnionHop-CLI-Setup-2.4.2.exe
- OnionHopV2-Portable-2.4.2-win-x64.zip
- OnionHopCLI-Portable-2.4.2-win-x64.zip

## v2.4.1 (2026-02-21)

Additions
- Added Update BridgeDB on Home to manually refresh bridge data after Tor is connected.
- Added BridgeDB last-update timestamp display on Home.
- Added Clear button in Logs with tab-aware behavior (App logs and DNS logs).

Fixes
- Improved BridgeDB refresh flow to force a fresh fetch (not stale runtime cache), with Tor-SOCKS routing when connected.
- Improved Home action layout so secondary controls render correctly and the BridgeDB action has dedicated space.

Packaging
- Bumped app/CLI/installer versioning to 2.4.1.
- Release assets include both GUI and CLI outputs so website latest-file lookup continues to work:
- OnionHop-Setup-2.4.1.exe
- OnionHop-CLI-Setup-2.4.1.exe
- OnionHopV2-Portable-2.4.1-win-x64.zip
- OnionHopCLI-Portable-2.4.1-win-x64.zip

## v2.4 (2026-02-18)

Additions
- Added Smart Connect (enabled by default) in the Home view for one-click Tor setup.
- Added country-aware Smart Connect planning that blends OONI Tor stats, recent OONI measurements, and optional CSV baselines.
- Added automatic Smart Connect fallback sequencing (direct/bridge strategies) with retry-on-failure behavior.
- Added OnionHop CLI (`OnionHopV2.Cli`) with interactive mode and command mode (`connect`, `disconnect`, `status`, `ip`, `newnym`, `plan`, `deps`).
- Added CLI country-selection support via `--exit` / `--entry` and a `countries` command to list available country codes.
- Added SOCKS-only system proxy scope for better browser and `.onion` compatibility.
- Added connection elapsed timer display on the Home status card.
- Added CLI installer with PATH integration and `onionhop` terminal launcher.
- Added CLI portable packaging script (`installer/build-portable-cli.ps1`).
- Added test coverage for `SmartConnectAdvisor`, `SingBoxLogProcessor`, and `TorLogHelper`.

Fixes
- Fixed connection flow to allow Smart Connect to safely override bridge/censorship settings per strategy when needed.
- Fixed elevated-requirement handling so `.onion` DNS proxy no longer hard-fails Smart Connect attempts when admin rights are unavailable.
- Fixed proxy behavior for SOCKS-only system mode by avoiding forced HTTP proxy assignment.
- Fixed CLI `status` to refresh missing direct IP when disconnected, and improved status event output when only IP/port fields change.
- Fixed CLI `ip` / `newnym` user feedback so commands always report a visible outcome (including unchanged IP or NEWNYM cooldown message).
- Fixed IP refresh behavior while connected to Tor so failed Tor-exit lookups no longer silently fall back to direct-IP reporting.
- Improved runtime diagnostics by extracting Tor and sing-box log processing into dedicated helpers and preserving recent status lines.
- Improved cleanup diagnostics with explicit disposal error logging paths.

Packaging
- Bumped app/CLI/installer versioning to `2.4.0`.
- Included both installers and both portable packages in the release asset set:
- `OnionHop-Setup-2.4.0.exe`
- `OnionHop-CLI-Setup-2.4.0.exe`
- `OnionHopV2-Portable-2.4.0-win-x64.zip`
- `OnionHopCLI-Portable-2.4.0-win-x64.zip`

Notes
- Sorry again for the previous release missing full installer/portable coverage.
- Website/README content was improved with clearer CLI and packaging instructions.
