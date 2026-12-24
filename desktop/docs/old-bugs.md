# Bugs of OnionHop 3 and what V4 does about them

Before V4 was started, the whole code of OnionHop 3 was read once more. This is the list of what was found. Every
line begins with the step of V4 that takes care of it. The steps are listed at the end of [lessons.md](lessons.md).
`gone` means that the function does not exist in V4, and the reason says why. A test checks that no line is without one.

Most of these bugs were found by reading and not by a report, and nobody has reproduced all of them.

## Fixed in 3.13

V4 must not make these mistakes again.

- [17, 18] The tunnel did not come back after Windows refused it an IPv6 address: the restart canceled itself. (#81)
- [18] The kill switch did not close when the administrator helper had crashed, and one late answer of the helper ended the connection.
- [18] Nobody watched the tunnel any more if it stopped while OnionHop was still connecting.
- [5] Smart Connect remembered a declined question or a missing file as a failure of the network.
- [9] After a cancel during the check of the components every later connect did nothing.
- [5] Smart Connect ignored the chosen exit relay.
- [13] While OnionHop was off it asked for the address of the computer every 15 seconds.
- [5, 14] Applying a saved bridge cut other bridges in the list at their commas.
- [6, 14] "Use Working as Bridges", `scan --use` and "Restore default settings" replaced the own bridges without asking.
- [5, 8] Public bridges were used without a word if none of the own ones could be used.
- [7, 14] A bridge line that was refused appeared in the log.
- [5] A saved copy of the advice for censored countries won over a newer one in the app.
- [23] After a crash the rule that sends all name lookups to Tor stayed behind, and no website opened.
- [gone] With Arti or ArtiHop the same rule sent the lookups to a port that nobody answered. Reason: "Only my browser" does not change the DNS settings any more.
- [3, 16, 22] Programs with a blank in their name were cut into two names and did not go through Tor.
- [3, 16, 22] Programs whose name was written in other upper and lower case did not go through Tor.
- [21, 22] On macOS the helper programs of browsers such as Chrome were not covered.
- [10] KDE kept the proxy of OnionHop after a disconnect, and a proxy that could not be set was reported as set.
- [6, 10] After a fresh install the system proxy was not switched on.
- [6, 10] A session with the tunnel overwrote the choice for the system proxy.
- [14] Fingerprints of relays that were typed in were checked only when Smart Connect was off.
- [12] Copying did nothing on Linux in an X11 session with wl-clipboard installed.
- [13] The result of the check for updates was shown nowhere.
- [13] The check for updates noted the address of the wrong setup file.
- [11, 26] The command line ignored options with a typing mistake and connected in another mode.
- [12] The automatic start of the AppImage pointed to a folder that is gone after a restart.
- [12] On Linux and macOS the desktop app did not clean up when the computer shut down or the user logged off.

## Not fixed in 3.13

- [5, 9] "Automatic" never reaches the second kind of bridge if the first one hangs, because there is no time limit for each kind.
- [5] Every automatic connect waits four seconds for a check that can never fail.
- [9] Connect while connected only disconnects.
- [9, 18] OnionHop says that it is disconnected before the tunnel has really stopped.
- [7, 9] A change of the exit country is reported as done without looking at the answer of Tor.
- [7] The reader for the answers of Tor stops too early at some long answers.
- [7] The message about a failure can hold lines of an earlier try.
- [9] A try counts as connected before real data came through, so the system proxy changes and pages open too early.
- [13, 18] A declined question for administrator rights and other reasons why a connect failed are hard to find on Home.
- [9] When all tries failed, the last message replaces the real reason.
- [7, 9] The display of the speed opens a new connection to Tor every second.
- [8, 9] Loading and testing bridges takes its time from the time of the try.
- [7] Two callers can share one check of the components. If one is canceled, the other one is too. (found by reading)
- [5] Smart Connect ignores the chosen source of bridges and the own front names on the ways it picks itself.
- [7, 8] New public lines of Snowflake, meek and dnstt never reach an installation that has a file with older ones.
- [8] Bridges are loaded with a web client that does not protect the name lookup.
- [8] Protected name lookups ask six servers one after the other. If all are blocked, the time is over before the normal lookup is tried.
- [8] Tests and downloads of bridges do not use the upstream proxy.
- [8] An old list of bridges counts as new after bad lines were removed from it.
- [8] Several kinds of bridges are tested at the same time and share one message and one lock.
- [8] For kinds of bridges that no online source has, the online sources are still asked first.
- [8] The search for bridges promises too much: an open port counts as working for obfs4, only the first front name is tested, and WebTunnel is not tested at its own address.
- [8] One connect can contact up to 80 bridges. The provider can see each of them.
- [8] obfs4 bridges with an IPv6 address are not tested by their handshake.
- [5] An own obfs4 line without iat-mode is not completed.
- [8] The file with loaded bridges is written in place, so a crash can lose it, and a shorter list replaces a better one.
- [8] No test runs a bridge test against a server on the same computer.
- [17] Starting the tunnel ends every program named sing-box or xray, also that of another VPN.
- [22] Split tunneling always sends browsers through Tor, and the page does not show it.
- [10] The HTTP proxy loses headers that appear twice, refuses uploads of unknown length and can cut off an answer when the browser has finished sending.
- [16] Names that end in .onion cannot be looked up through the DNS of the system.
- [14] Some lines of the log are collected twice, and clearing the log misses the second copy.
- [6, 14] "Restore default settings" does not ask first and leaves some settings as they are.
- [8] Shortly after the start OnionHop loads new lists of bridges also when it is not connected.
- [12] After a change of the language some older texts keep the old one.
- [14] macOS shows the choice of the tunnel stack although it has no effect there.
- [12, 18] "Connect at start" does not wait for the search for a block that was left behind.
- [13] The first start is always in English.
- [14] Some settings stand in the wrong group, for example the update channel beside the Tor engine, and "Block LAN access" works the other way round than people expect.
- [25] An onion service is removed without a question, and its address is lost for good.
- [12] Some controls keep the colours of the old theme after a change between light and dark.
- [12] The font for addresses exists only on Windows.
- [14, 22] Some long lists draw every row at once and are slow.
- [14] The importance of a log line is guessed from English words.
- [6] The app and the command line write the same settings file without a lock. The last one wins.
- [10] "DNS leak protection" is on by default, so that people who only use a browser are asked for administrator rights too.
- [26] `config save` says that it saves the options of the connection, but connect uses only three of them.
- [17, 26] The command line on Windows cannot start the administrator helper by itself.
- [26] `disconnect`, `status` and similar commands do not reach a running OnionHop, but say that everything went well.
- [26] JSON output is mixed with other lines in some commands, and texts in it are not escaped.
- [4, 21] The Mac app lacks the program for "2 hops" and the one for volunteering.
- [4, 15] The check of the packages does not know all programs, so one can be missing.
- [3] Some tests end early on other systems and count as passed instead of skipped.

## Gone together with a function

- [gone] The "strict" switches for the first and the middle relay had no effect. Reason: Tor has no such function, so the switches are gone.
- [gone] Switching the system proxy off while connected and starting with it off treated .onion names differently. Reason: "Only my browser" has no DNS rule any more.
- [gone] Smart Connect searched the folder Downloads for files with measurements. Reason: measurements are not used any more, the advice of Tor counts.
- [gone] The choice of the DNS provider had no effect in some cases. Reason: names go to Tor as names, so there is no provider to choose.
- [gone] "Circuits" on Home counted something else. Reason: the counter is gone.
- [gone] The Arti engine counted as connected before it was. Reason: Arti as an engine is gone, ArtiHop stays.
- [gone] The command line switched .onion names off without administrator rights, also where the helper could have done it. Reason: "Only my browser" has no DNS rule any more.
- [gone] With Xray as the tunnel program names could go out directly and rules had no effect. Reason: Xray is gone, sing-box is the only tunnel program.
- [gone] The first tunnel on macOS needed a download of Xray. Reason: Xray is gone, and packages are complete.
- [gone] If Windows refused one DNS rule, all of them were removed. Reason: "Only my browser" has no DNS rule any more.
- [gone] The interface for a browser extension misread some settings. Reason: there is no extension, so the interface is gone.
- [gone] The status in Discord showed a wrong time. Reason: the function is gone, it told others that somebody uses Tor.
- [gone] The page for front names loaded lists of countries as soon as it was opened. Reason: the page is gone, front names are tested by the app itself.
- [gone] Tables in the release notes could hardly be seen in the light theme. Reason: the app links to the release notes.
- [gone] The option for another data folder worked only for some files. Reason: only the macOS version that ran as root needed it.
