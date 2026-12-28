# Lessons from OnionHop 3

OnionHop 3 learned these things the hard way, most of them from reports of its users. V4 is written anew, so every
lesson is written down here, with a test or a check in V4 that keeps it.

How to read a line: `[step of V4 that takes care of it] rule (issue number or version it comes from)`. The steps are at
the end of this page. A test makes sure that every issue the old program mentions has a line here.

## Bridges

- [5, 9] Many failed bridges are no failure while Tor makes progress. (#44)
- [8] Public bridge lists are mixed at every try, so that not everybody uses the same ones. (#44)
- [5, 8] Own bridges are used only when they are chosen, and then nothing else, also when none of them can be used. (#70, 3.13)
- [5] A chosen kind of bridge really comes first or is the only one. (#70, #89, 3.13)
- [6, 14] Own bridges are only ever added by an import or a test, never replaced. (#70, 3.13)
- [5] Tor accepts at most 510 bytes of settings for one bridge. A line that is longer is left out, the others stay. (#93)
- [5] Of a long list of front names each Snowflake line gets a random share that fits. (#93)
- [5] AMP is a setting in the bridge line and never an option of the program. It needs a Google front. (#71, 3.9)
- [5, 14] The AMP switch for Snowflake exists in the app and in the command line. (#45)
- [5] A line without a kind is recognized by its settings, and a plain line stays plain. (3.4.5, 3.11.1)
- [5] meek, meek_lite and meek-azure are the same kind. (3.9)
- [5] Pasted text is repaired: the word Bridge in front, HTML signs, invisible characters, a name behind the line.
- [5] A pasted line can never add another option to Tor's configuration.
- [5, 14] Lines are never cut at commas, Snowflake and WebTunnel lines contain some. (3.13)
- [5, 14] A saved bridge keeps its own kind. (3.7.6)
- [8] obfs4 works only if its handshake succeeds, WebTunnel only if its own address answers. An open port proves nothing. (#74)
- [8] Snowflake and meek are tested at the front they really use, with the name they really send. (3.9, 3.10)
- [8] A test never leaves zero bridges, keeps what it found when the time is up, and is not believed if fewer than one in five answer. (#74)
- [8] Short lists are tested but never cut down, and the user is told when none answers. (#98)
- [8] A test never contacts addresses at home, private ones or examples.
- [8, 9] If bridges answer but the bridge program gets no connection, the message names the firewall on this computer. (#74)
- [8] Loading bridges never takes its time from a try, and before the first connection nothing is loaded without a click. (3.9, 3.11)
- [8] The check of a server's certificate is set in one place only. Set twice, every TLS test failed. (3.6.1)
- [14] The bridge in use stands on top. Copy takes only that one, and every row has its own copy button. (#56, #69)

## Finding a way to Tor

- [5] Tor's own advice for a country comes first, with its bridge lines unchanged. (3.9)
- [5] Of the saved and the bundled advice the newer one counts. (3.13)
- [5] The built-in risk of a country is a lower limit. Bad measurements alone never start bridges.
- [5] The country can be found without asking anybody: the setting, the last known country, the time zone. (3.9)
- [5, 8] A bad test result moves a way to the end. It never removes it. (3.9)
- [5] A try goes past its time limit only while Tor really moves on, and never for long. A limit set by the user is exact. (3.9)
- [5] Only reasons that come from the network are remembered for the network. A declined question or a missing file says nothing about it. (#89, 3.13)
- [5] Networks are told apart by their router when their address is not known. (#89)
- [5, 6, 11] With bridges chosen there is never a direct try.
- [5, 9] A chosen exit relay is never dropped without a word. If it is gone, that is the reason shown. (3.12.1, 3.13)
- [7, 9] A country without an exit is found before Tor starts and not after minutes.
- [7] With a bridge Tor cannot use a chosen entry country or first relay, and the app says so.

## Connecting

- [9] Tor at 100 % does not mean that it works. Real data has to come through first, or the way is not remembered as a good one. (#98)
- [7, 9] A timeout names the step where Tor stopped. (#89)
- [9] A time limit in the program is not a cancel by the user. (#65)
- [9] If Tor or the tunnel ends while connecting, the app never stays in between. (#81)
- [9] Cancel works at every step, also while files are checked, and the next connect works again. (3.13)
- [9] A network adapter without a gateway is not offline, for example with PPPoE. "No internet" needs more than one address that does not answer. (#43)
- [9] The exit address is asked again if the first answer is late, and an old answer never overwrites a newer connection. (#89)
- [9] The exit shown is the one that normal traffic uses.
- [9] Tor accepts a new route only every ten seconds, so all buttons share one limit.
- [13] No address lookup while OnionHop is off. The country of an address is an estimate and is called so. (3.13)
- [11, 26] The app and the command line take the same way. (#89)

## Tor and its programs

- [7] Bridge programs start also from a folder with a blank in its name. (#51)
- [7] Bridge programs have the same path at every start and never lie in a temporary folder, or a firewall blocks them. (#74)
- [7] Program names fit the system exactly: no .exe on Linux and macOS. (#42, #65)
- [5, 7] Conjure needs a program of its own. V4 does not have it and says so when such a line is pasted. (#64)
- [7] WebTunnel runs through lyrebird, because its own program cannot use an upstream proxy. (#88)
- [7] If a bridge program does not start, the message says why: blocked, wrong system, no right to run. (#74)
- [7] An update of the app also replaces Tor and the bridge programs. A file in use is replaced at the next start. (#93)
- [4, 7] Every package holds the same versions, and everything that is downloaded is checked by its SHA-256. (3.8.3)
- [4] Programs fit the processor and the system, also a 32 bit system on a 64 bit processor. (#89, #95)
- [7] Programs left from an old session are stopped, but only OnionHop's own, found by their full path. (#74, 3.8.6)
- [7, 12] Tor ends when OnionHop ends, crashes or is killed. Nothing optional runs before the clean-up. (#87)
- [7] The output of Tor's programs is UTF-8. The output of Windows' own tools is not. (#91)
- [7] On Linux Tor gets the folder of its libraries.
- [4] ArtiHop starts without the Visual C++ runtime. (3.8.6)
- [25] ArtiHop makes three hops with bridges, and its state and cache are cleared together. (3.12)
- [7, 15, 23] Whoever goes back to 3.x gets the programs of 3.x again.
- [25] Onion services keep their key and address, survive an update and never make a connect fail. (#77)
- [23] Nobody loses a running onion service without being told.
- [8, 25] Lists of countries and relays come with the app and are renewed through Tor. A request that fails does not make an old list new. (3.11)

## Local proxies and the system proxy

- [10] Programs that know only HTTP need the HTTP proxy beside SOCKS. If it fails, SOCKS still works. (#28)
- [10] When one side has sent everything, the other side may still answer. (#89)
- [7, 10] Shared with the home network, Tor itself listens there, so that every device has its own routes. A missing address stops the connect. (#85, #89)
- [13] The addresses for other devices are shown on Home with a copy button. (#85)
- [7, 10] The ports stay the same when Tor starts again.
- [10] "Only my browser" never asks for administrator rights. (#84)
- [10] "Only my browser" never changes the DNS settings of the computer. (3.13)
- [6, 10] A fresh install switches the system proxy on. (3.13)
- [10] A system proxy left by a crash is removed, somebody else's is never touched. (3.7.5, 3.13)
- [10, 11] The command line sets the system proxy, only `--proxy-scope local` does not.
- [18] An upstream proxy is reached directly. One on this computer does not work inside the tunnel, and that is explained before connecting. (#80)

## Tunnel

- [16] Tor and all its programs go out directly, before every other rule. (#80)
- [16] The rule for DNS comes after them, or Snowflake cannot find its broker.
- [16] Blocked wins over direct, and own rules come before general ones. (#55)
- [16] Rules for countries and address ranges work although programs get made-up addresses. (#55, #68, #92)
- [16] UDP is blocked for Tor programs and for the whole computer, never for programs that go out directly. (3.7.11)
- [16, 18, 24] The names a program asks for take the same way as its traffic. (3.8)
- [16, 18] Sites that go out directly ask the DNS server of the network, also after a change of the network, and still load when Tor stalls. (#92)
- [16, 18] A made-up address is gone soon after a stop and never means another site later.
- [22] A site list that is unknown or missing never stops a connect. Lists are kept on the disk and loaded through Tor. (#68)
- [3, 16, 22] Programs are found by name in any case, without .exe and with blanks, and by the 15 letters that Linux keeps. (3.13)
- [22] "Some apps" says plainly that everything else shows the real address. (3.8)
- [22] Programs that bring their own Tor stay outside the tunnel.
- [17] If Windows refuses the tunnel an IPv6 address, it starts once more without it, at the start and later. (#81)
- [18] The app gives a hint when parts of IPv6 are switched off in Windows. (#81)
- [16, 24] Without IPv6 in the tunnel no IPv6 leaves the computer.
- [16] The packet size of the tunnel stays adjustable, and its stack on Linux and macOS. The strict route is always on. (#31)
- [6, 20] Linux uses the gVisor stack, because ufw and firewalld block the other ones. An old "Mixed" is changed once. (#97)
- [17] The adapter is called OnionHop at every connect, and what an older version left behind is removed.
- [17] Only programs started by OnionHop are stopped, never those of another VPN.
- [18] The tunnel is checked with a new connection. "Leak" is shown only when it is certain, and "not sure" is never shown as good. (#83)
- [18, 19] Programs that were online before keep their old connections. The app cuts them or says so. (#83)
- [18] A foreign system proxy catches the programs before the tunnel does. The app says so. (3.7.5)
- [20] On Linux only the tunnel is root and not the whole app. Closing the password window means no. (#90)
- [18, 20] Root needs no question. Without a desktop one sentence says what to type, and files belong to the user afterwards. (#89)
- [2, 20] Root cannot read inside a mounted AppImage, so the programs are copied first.
- [21] macOS uses the System stack and asks for the password before Tor is ready.
- [2, 21] On macOS no DNS question goes past the tunnel, and the old DNS servers always come back.
- [21] There is one Mac version for each processor.

## Administrator rights and the block

- [17] The helper belongs to one user, and both sides prove who they are.
- [17, 18] The helper gets enough time on slow computers, the real reason of a failure is shown, and a late success is undone. (3.11.1, 3.13)
- [17, 23] The setup and the helper also work when the administrator is another account than the signed-in user.
- [17, 23] The app, the command line and a portable version never take each other's helper.
- [3, 15] The logon task of 3.x never opens a window with administrator rights.
- [17, 23] The setup of V4 removes the logon task of 3.x and looks whether it is gone.
- [18, 19] The block stays after a failure, a crash and a failed reconnect. Only the user lifts it. (3.8.3)
- [18, 19] Closing OnionHop while connected is a stop and no crash, so the block opens with it. (3.13)
- [19] "Blocked" is shown only after the block was read back. A block that was left behind is found at the next start. (3.8.3)
- [19, 20, 21] While Tor connects behind the block, a browser sends nothing.
- [17, 18] If the helper is killed, a hint and a button appear, not a broken network without a word. (3.13)
- [19] Tor-only mode writes down first what it changes, restores exactly that, and the uninstaller switches it off. (#94, 3.13)
- [19] Windows Firewall refuses rules with short 8.3 paths in the user's folder. (#96)
- [14] A switch that changes traffic can always be found. (3.8.3)

## Window and texts

- [12, 14] A list that is filled again never overwrites the saved choice. (#57)
- [13] Home answers one question: am I protected? It shows the real state and never guesses from words. (#73)
- [13] The address is large, and the buttons stay in one row under the state. (3.8.5)
- [12] The icon beside the clock shows the state by its shape, not only by its colour. (#59)
- [12] The window and its buttons fit on small and scaled screens, and it opens only on a screen that exists. (#67)
- [12] The menu stays folded or open as the user left it, also after OnionHop was closed. (3.13)
- [12] Linux draws the window buttons itself, so OnionHop draws none there. (#99)
- [12] Number fields show their whole value. (#79)
- [12] Every text follows the chosen text size. (3.12.1)
- [12] Long translations never cut off the state or push a button out. (3.8.4, 3.8.5)
- [12] Addresses, bridge lines and ports stay left to right, also in Persian.
- [12] A text that exists twice or is missing never stops the app. (3.0.1)
- [12] A date with a fixed pattern uses the Western calendar, also on a Persian system. (3.8.3)
- [12] A row that has no effect at the moment looks like it and says why. (3.8.3)
- [12] Page Up and Page Down scroll every page, and scroll bars can be seen. (3.9)
- [12] The menu of a text field is translated and has Delete. (3.7.11)
- [12] Disconnecting never freezes the window. (3.8.2)
- [12] Closing hides or ends OnionHop as set. A second start shows the window, also when the first one hangs. (3.13)
- [14] The log stays fast with many lines, and export contains all of them. (3.7.7)
- [7, 14] No full address, bridge line, front name, password or user name appears in the log or a report, also not from a line that was refused. (#81, #98, 3.13)

## Settings, versions and packages

- [6] Saving works from everywhere and never loses the last change. A broken file is put aside. (2.4.4)
- [6] Values that 3.x saved without a choice of the user get the corrections of 3.13.
- [6] Encrypted values survive the import, and a damaged one is named.
- [13] Android releases and odd words in the name of a release never break the update notice. (3.13)
- [28] Links in the app lead to pages that exist. (#100)
- [11, 26] A retired option gives a warning and still connects. A typing mistake ends with exit code 2 and is not started again by a service. (3.13)
- [3, 11, 12] SIGTERM, SIGHUP and Ctrl+C disconnect first. A second Ctrl+C ends at once. .NET 10 does nothing of this by itself. (#89, 3.13)
- [11] The command line starts without libicu, writes numbers the same in every language and no moving signs into a log file. (#89)
- [11] Missing folders are created, a path is never empty, and a package that root unpacked works for everybody. (#89, #90)
- [15, 23] A package without its main program is never published.
- [15, 23] Every program carries full publisher data, and the Windows version is built without ReadyToRun. Virus scanners took it for malware otherwise.
- [23] The setup closes the app and its helpers before it copies files. It asks and waits. If something stays open, it stops with one sentence and has changed nothing. (3.13)
- [23] The setup never ends a whole tree of processes. That of V4 ends no program by force at all. (3.13)
- [26] The AppImage starts without libfuse2 and exists for ARM. (#95)
- [26] The Arch packages are made automatically or not at all, so that none is outdated. (#75)
- [28] The README says which systems work and which do not, for example old versions of macOS. (#62)

## Steps

| Step | Content |
| --- | --- |
| 1 | First experiments |
| 2 | Experiments on macOS and with setups |
| 3 | Project layout, fixed names, common types, guard tests |
| 4 | List of bundled programs, data, test lab |
| 5 | Bridge lines and the order of tries |
| 6 | Settings and import from 3.x |
| 7 | Tor engine |
| 8 | Bridge supply and bridge test |
| 9 | Connecting, watching, reconnecting |
| 10 | Local proxies, sharing, system proxy |
| 11 | Command line that connects or says why not |
| 12 | App frame |
| 13 | Home, first start, update notice |
| 14 | Bridges, settings, log and About |
| 15 | First preview: only my browser |
| 16 | Routing plan and tunnel configuration |
| 17 | Helper on Windows |
| 18 | Whole computer and some apps |
| 19 | Block and Tor-only mode on Windows |
| 20 | Helper and block on Linux |
| 21 | Helper on macOS, Mac app and Mac command line |
| 22 | Apps and sites |
| 23 | Windows setup, update, what 3.x left behind |
| 24 | Second preview: whole computer and apps |
| 25 | ArtiHop, choice of a relay, search for bridges, onion services |
| 26 | Complete command line, Linux packages |
| 27 | Bridges from the computer to the phone |
| 28 | Languages, README, website |
| 29 | Third preview, only fixes from here on |
| 30 | Release 4.0, the old code is deleted |
