# OnionHop V4

The new desktop program for Windows, Linux and macOS, written from scratch in C# on .NET 10 with Avalonia. It is not
finished. The program people use today is OnionHop 3 in the folder `OnionHop/`, which stays there until 4.0 is released.

## What lives where

| Folder | Content |
| --- | --- |
| `src/OnionHop.Tunnel` | Plan of the routes, configuration of sing-box, messages to the helper. Pure functions. |
| `src/OnionHop.Helper` | The only program that ever runs as administrator or root. Small on purpose. |
| `src/OnionHop.Core` | Connecting, bridges, Tor, settings, updates. Knows no window and no operating system. |
| `src/OnionHop.Platform` | What differs between Windows, Linux and macOS: system proxy, start of the helper, automatic start, list of apps. |
| `src/OnionHop.App` | The window. The file is still called `OnionHopV3`, because firewall rules and scripts of the users name it. |
| `src/OnionHop.Cli` | The command line. |
| `tests/OnionHop.Tests` | Tests of everything without a window. `Guards/` checks the rules below. |
| `tests/OnionHop.App.Tests` | Tests of the window, without showing one. |
| `tests/FakeTor` | A small stand-in for Tor, for tests from end to end. |
| `tools/OnionHop.Fetch` | Loads the bundled programs and checks them. |
| `packaging/windows` | The setup for Windows, in two forms, and the text for the page of its download. |
| `docs/lessons.md` | What OnionHop 3 taught us, with issue numbers. Read the part you work on before you start. |
| `docs/old-bugs.md` | Known bugs of OnionHop 3 and what V4 does about them. |
| `docs/volunteer-helper-windows.md`, `docs/volunteer-helper-linux.md` | What only a person at a real computer can try: the question for administrator rights. |

Helper references only Tunnel. Core references Tunnel, Platform references Core, App and Cli reference both. Nobody
references App, Cli or Helper, and nothing here references the old folder `OnionHop/`.

## Build and test

You need the .NET SDK 10.0.400 or newer. In this folder:

```
dotnet build OnionHop.slnx -c Release
bash ci/build-and-test.sh
bash ci/build-and-test.sh Guard
```

The second line builds and runs all tests, the third one only those with `Guard` in their name. On Windows use Git
Bash, or start `artifacts/bin/OnionHop.Tests/release/OnionHop.Tests.exe` and `OnionHop.App.Tests.exe` by hand. The build
output is in `artifacts/`. A warning is an error.

No test changes the computer it runs on: no network settings, no firewall, no real Tor. Tests that need this run only on
GitHub.

The configurations of the tunnel are stored in `tests/OnionHop.Tests/Tunnel/configs`, one file per case of
`TunnelCases.cs`. If you change them on purpose, write them anew and read the difference in git:

```
ONIONHOP_WRITE_CONFIGS=1 bash ci/build-and-test.sh StoredConfig
```

`tests/OnionHop.Tests/Tunnel/routes.txt` says where every kind of connection has to go. A test walks through the rules
for each row. The workflow `desktop-tunnel-config.yml` shows the stored files to the real sing-box and tries the rows
with it (`ci/check-tunnel-configs.py`, `ci/tunnel-lab.py`). Start it after a new version of sing-box or a change of the
rules, by hand or by a push to a branch such as `ci/v4-tunnel-1`. The run is always green, so read its summary. The
scripts change the machine and refuse to run anywhere else.

The workflow `desktop-helper.yml` starts the real helper with the real sing-box on a Windows Server: up and down, programs
ended by force, a changed sing-box, a second user (`ci/helper-lab.ps1`, `RealHelperTests.cs`). Start it after a change of
the helper, by hand or by a push to a branch such as `ci/v4-helper-1`. It is always green too, so read its summary.

`desktop-tunnel-real.yml` does all of it together with the real Tor on three machines with Windows. Start it after a change of
the tunnel, the block or the connection, by hand or by a push to a branch such as `ci/v4-tunnel-real-1`. Its summary says
GREEN or RED for each:

- `tunnel` (`ci/tunnel-real.ps1`): the command line, then the whole computer and some apps through the parts that the app uses
  (`RealTunnelTests.cs`, `RealBlockTests.cs`). It ends the tunnel program, Tor, the helper and the command line by force and
  takes parts of the block away.
- `tor-only` (`ci/tor-only-real.ps1`): OnionHop 3.13 switches the Tor-only mode on and V4 off, and the other way round. It also
  tries what the uninstaller calls.
- `machines` (`ci/machines-real.ps1`): Linux inside Windows, with an open and a closed home network. Only here there is no IPv6.
  GitHub has lost the contact to three of the first nine of these machines, and then there is no result. It also lost one of
  three on which no part of OnionHop ran, while Linux was being installed. So start it again if this part is missing.

They record what goes over the network adapter and look there for names, UDP and IPv6 of programs that belong to
Tor. One program sends all the time (`ci/tunnel-sender.ps1`), so the result also says when and for how long something got past
Tor between two states. Another one hangs up at once (`ci/tunnel-hasty.ps1`), so that the tunnel cannot find it any more.
With the block that has to be never, from before Tor starts until the user lifts it. After each end routes, names, proxy,
filters and every rule of the firewall have to be as before (`ci/tunnel-machine.ps1 state`).

`desktop-tunnel-linux.yml` does the same on Linux: Debian, Ubuntu, Fedora and Arch in containers, and an Ubuntu with systemd
and ufw (`ci/tunnel-linux.sh`, `ci/tunnel-linux-inside.sh`). It starts by a push to a branch such as
`ci/v4-tunnel-linux-1`.

A new version of sing-box needs its own checksum in `versions.json`, for the archive and for the program inside. The
helper starts nothing else. `OnionHop.Fetch` says which value it has found.

GitHub builds every push to `v4` and `master` that changes this folder. On `v4` a red job does not fail the run, so
look at the summary of the run.

The pictures of the controls and of the window are stored in `tests/OnionHop.App.Tests/Pictures`, in English, German and
Persian, dark and light, with small and large letters. A picture that differs is written to
`artifacts/bin/OnionHop.App.Tests/release/pictures`. If the look changes on purpose, store them anew and look at each one:

```
ONIONHOP_NEW_PICTURES=1 bash ci/build-and-test.sh It_looks_as
```

What the page Home says is a pure function, `HomeText.From` in `src/OnionHop.App/Home`: from the state of the connection
and the settings to every word, button and line of the page. The view only draws it. A new state or reason needs its texts
in `Languages/en.json` and `de.json`, and the tests name what is missing. The page Bridges works the same way with
`BridgesText.From` in `src/OnionHop.App/Bridges`.

`.github/workflows/desktop-app.yml` opens the real window on Windows and on a virtual desktop of Linux, connects with the
real Tor and ends the app in every way, also with a crash (`ci/app-windows.ps1`, `ci/app-linux.sh`). Then it uses every page
(`ci/app-pages.ps1`, `ci/app-pages.sh`). It reads the page as a screen reader does and compares it with what Tor and the
network say. On a second Windows it chooses the whole computer in the window (`ci/app-tunnel.ps1`), kills the tunnel program,
the helper and the window, lifts the block with the button that Home shows then, and compares the machine with what it was
before. `ci/window-archive.sh` packs the window that was tried on Windows, with the helper and the program of the tunnel
beside it, for people who test it. Start it by hand, or push to a branch `ci/v4-app-*`. The run is always green, so read its
summary, also for red tests, and look at its pictures.

The engines are tried with the real programs only on machines of GitHub: `.github/workflows/desktop-real-tor.yml` runs
`ci/real-tor.sh` when it is started by hand, or for a push to a branch `ci/v4-tor-*`. In the same way `desktop-bridges.yml`
(branches `ci/v4-bridges-*`) runs `ci/bridges.sh`: it counts how many of the public bridges in `data/bridges` answer the
bridge test, and loads new lists directly, through Tor and from Tor's bridge service. It prints numbers and never a bridge.

The command line is tried there as people use it: as a service, from a script, through public bridges and with ArtiHop.
`.github/workflows/desktop-cli.yml` runs `ci/command-line.sh` when it is started by hand, or for a push to a branch
`ci/v4-cli-*`.

`desktop-censored.yml` runs `ci/censored.sh` in the same way: the normal `connect` in a container behind a firewall that
first blocks all public relays, then everything but web traffic too, and then everything. It is also done with the
clocks of Iran and Moscow, because there OnionHop begins with bridges. It says after how many seconds and with which
kind of bridge it connects, or after how many it says that nothing gets out. It also tries `scan`. Start it after every
change of the plan of the ways or of the bridge test. `desktop-testers.yml` packs the command line with all its programs
and licences for people who want to try it (`ci/testers-archive.sh`), and tries each archive on a computer that has
never seen it (`ci/try-testers-archive.sh`). The archives stay with the run. They are no release, because OnionHop 3
would offer that as a new version. A push to a branch `ci/v4-censor-*` starts both.

Whole connections with the real Tor and the real proxy setting are tried in the same way, from the click to the end:
`.github/workflows/desktop-connection.yml` runs `ci/real-tor.sh RealConnectionTests RealTorTests`, by hand or for a push to
a branch `ci/v4-loop-*`.

## A connection

It is made from four things: the computer (`ThisComputer` in Platform), the settings (`UserData`), the bridges
(`BridgeSupply`) and the helper (`TunnelHost`). `ConnectionService` takes them, and `Connecting/RealParts.cs` is the one
place that puts the rest together. The command line does it in `OpenConnection.cs`, the window in `Start/RealConnection.cs`.

- Call `CleanUpAsync` once at the start of the program. It takes away what a crash has left.
- `WhyNot(request)` says what this version cannot do yet, before anything starts. Today that is the tunnel on macOS, and the
  block with it. On Linux it also says so when the block is wished for and neither nftables nor iptables is there.
- `Connecting/TryRunner.cs` tries one way after the other. A bridge that stands still is given up after a minute, and after
  half a minute as long as another kind that has answered the test waits for its first turn. Then it gets a second try with
  all its time. A time that the user has set is exact.
- `Covering/TunnelPlanner.cs` makes the plan of the tunnel out of the request and of what the network says. It asks nobody.
  `TunnelKeeper.cs` leads the helper by it, starts, checks and ends the tunnel, and hears when it dies.
- "Connected" with a tunnel means that a page came through the tunnel itself. When its program ends, Tor is paused at once,
  so that nothing hangs that could go out elsewhere, and goes on when the tunnel is back.
- What the tunnel alone does not hold: programs that were online before the connect, all programs in the moment its own
  program starts again, and a program that ties itself to the network adapter. The block closes all three. Without it the
  first two are notices in the snapshot, and the switch of the block says the third.
- The block stands before Tor starts and is called on only after the helper has read it back. It is in the filters of
  Windows and not in a program, so it stays whatever dies, also after a connection that failed. Only the user lifts it, with a
  disconnect or `ReleaseTrafficAsync`. `ITunnelHost.Look` finds one that was left, without asking for rights, and the next
  start of the program offers to lift it. `BlockKeeper.cs` in the helper looks every five seconds whether a part is gone, says
  so and puts it back.
- With "Some apps" the block keeps only the chosen programs in, by their path, on every adapter but the tunnel. Windows looks
  up names for all programs, and then it may do that only through the tunnel, on the ports 53 and 853.
- What the tunnel and the block do not hold stands below under "Known limits".
- The Tor-only mode is a switch of the firewall and works without a connection too. Its rules and its record are those of
  3.13, so that each version can undo the other. V4 reads the record only if an administrator or the system owns it.
- If the helper dies, something of the tunnel can stay in Windows. The snapshot then says `RepairNeeded`, and `RepairAsync`
  takes it away. It asks for the rights again.
- `Settings/RequestFrom.cs` makes a request out of the settings, and it is the only place that knows both.
- `Snapshot` says everything that is shown. Whoever shows it has no state of its own.
- On Linux the helper comes through pkexec, or directly if OnionHop runs as root. A DEB or RPM package keeps it in
  `/usr/lib/onionhop`. From everywhere else it copies itself and sing-box to `/var/lib/onionhop/core`, where only root can
  write, and goes on from there. A second process waits for the end of the helper and takes the tunnel away if that was no
  good end (`Linux/LinuxWatcher.cs`). Rules, routes and packets of ours have the numbers in `LinuxNumbers.cs`.
- While a tunnel stands on Linux the helper looks every five seconds whether another program has emptied the firewall or
  removed the rules for the routes, and mends it.
- systemd stops a service by telling app and helper at the same time. The helper then gives the app ten seconds to say
  whether the block stays. After that it ends by itself, and the block stays.
- At the end close the service first, then the helper, the supply and the computer.

What OnionHop asks by itself:

- Before it is connected: three websites through Tor, to see whether data comes through and where it comes out. Two answers
  are enough.
- Where Tor is often blocked before the first try, and everywhere else after a first try that looks blocked: a few bridges
  directly, to see which ones answer, and the STUN servers of the Snowflake bridges, because Snowflake needs UDP.
- When nothing comes through: a few large servers past Tor, to tell a computer without internet from a blocked Tor. Like the
  test of the bridges this goes through the upstream proxy, if the user has set one.
- While it is connected: the same websites every five minutes and after a new route. If the exit changes during such a look,
  a second one follows. Half a minute after the connect, and once a day, new lists of bridges.
- With a tunnel: the front page of `www.torproject.org` through the tunnel, after the connect and after each new start of
  the tunnel program. It takes up to three tries.
- The websites of the look are asked without a login, because a browser comes out where such a request does. Everything else
  has a login of its own, so that Tor takes other relays for it.
- `JoinedConnectionTests.cs` counts these visits. If you add one, that test has to know it.
- The window adds only the question for a newer version, through Tor. Your own address and new bridges are asked for after a
  click, and `WebWay` names the way each time. The page says before the click what the provider can see.

## The command line

`OnionHopV3.Cli help` shows all commands and options. They are tables in `Command.cs` and `ConnectOptions.cs`, and every
name and value of 3.13 is still in them. What V4 does not have any more is accepted with one line that says so.

- Results go to the output, everything else to the errors. With `--json` or `json on` the output has only JSON, one object
  in each line.
- It ends with 0 after a connection that the user ended, 1 if something did not work, 2 after a typing mistake and 130 if
  it was stopped before it was connected. An old proxy of the system that could not be put back is a 1 too.
- `scan` goes to the bridges past Tor, so it says before what the provider can see. It loads no list, and without internet it
  keeps nothing.
- `status`, `watch`, `newnym`, `exit-country` and `proxy` work at the prompt that holds the connection. They wait up to ten
  seconds for the result, so that the next line of a script sees it.
- The options are laid over the saved settings, and `Settings/RequestFrom.cs` in Core makes the connection out of them, as
  in the app. A choice that cannot count is said.
- `--mode tun` is always the whole computer. Rules for programs and sites come from the saved settings, and so does the block.
  If the connection fails by itself or the program is killed, the block stays, and the line that says so names `disconnect`,
  which lifts it.
- `tor-only on`, `off` and `status` have the words and the results of 3.13.
- A computer without a desktop has no proxy setting. The connection stands all the same, and one line says so.

## The setup for Windows

`packaging/windows/OnionHop.iss` is one script with two forms. `build.ps1 preview|real <folder of the window> <target>` builds
one of them, only on GitHub, with an Inno Setup whose checksum it knows. A form has to fit the version: everything below 4 is a
preview, also for the program itself, which then keeps its settings in a folder of its own.

- The preview is a program of its own with the name "OnionHop Preview", in `Program Files`. It changes no file, task, rule or
  setting of an OnionHop 3 and does not close it. Both have the same single window, so only one of them can be open.
- The real one has the id, the folder and the names of 3.x (`Contracts.WindowsSetup`). It asks a running 3.x to end, removes
  its logon tasks and all old files, looks whether they are gone, and only then copies. If 3.x uses something that V4 cannot
  do yet, it asks, and without an answer 3.x stays. If the administrator is another person than the signed-in user, it stops.
- The helper and sing-box lie in `Program Files/OnionHop/core/<version>` for both, with the file `of-the-setup.txt`. A copy without
  a setup puts its own version beside it and removes older ones, but never a folder with that file.
- Neither ends a program by force. What does not close stops the setup with one sentence, before anything was changed.
- The files are not signed. `README-setup.txt` says what Windows shows then. A signature has its place in the script
  (`SignToolName`).

`.github/workflows/desktop-setup.yml` builds all of them and tries them with the released 3.13 and the real Tor. Start it after a
change of the setup, by hand or by a push to a branch such as `ci/v4-setup-1`. It is always green, so read its summary. Each part
compares files, tasks, services, rules, routes, names and proxy before and after:

- `preview` (`ci/setup-preview.ps1`): beside a 3.13, updated over itself, removed while connected and after a crash.
- `real` (`ci/setup-real.ps1`): over a connected 3.13, and back to it.
- `stops` (`ci/setup-stops.ps1`): everything that stops that setup, and what a crashed 3.13 has left.
- `turns` (`ci/setup-turns.ps1`): an installed OnionHop and a copy without a setup, one after the other.

What a crashed 3.x has left, its block and its rule for names, is no matter of the setup. The program finds it at each start, Home
names it, and "Repair" removes it.

## The uninstaller

`OnionHopV3.exe --disable-tor-only-mode` switches the Tor-only mode off, and `OnionHopV3.exe --remove-leftovers` lifts a block
and takes away what else is left of a tunnel. Both open no window, end with 0 if nothing is left and with 1 if something is.
They must run before the files are deleted, else nothing is left that can lift the block. The uninstaller of the setup asks
before it goes on after a 1. It leaves the settings, the bridges and the files of Tor, and says where they are. The driver Wintun, which Windows keeps
from the first tunnel on, stays too, because another VPN program can use it.

## Known limits

With "Some apps", on every system:

- A ping goes out directly, also one of a chosen program, because no ping has a program and Tor cannot carry it.
- TCP without a known program goes through Tor, because it can come from a chosen program that has hung up at once. Linux
  inside Windows, virtual machines and containers have no program either. So in this mode they use Tor for TCP, and their UDP
  is refused.

On Windows:

- With "Some apps" a program that is chosen by its name alone gets its filter when it runs. The helper looks for new ones every
  five seconds and before each start of the tunnel program. So one that is started while there is no tunnel can be outside for
  up to five seconds, and after the end of the helper until the next connect. A path or a folder has no such gap.
- With "Some apps", if somebody has switched on DNS over HTTPS in Windows itself, those questions use the port of all websites
  and the block does not hold them. Nobody has tried yet what Windows does then.
- In Tor-only mode Windows still looks up names past Tor, except through the tunnel. The bridge programs need this way too, and
  Windows asks for all programs in one place.

On Linux:

- With "Some apps" there is no block, because the firewall of Linux does not know from which program a connection comes.
- Without the block, programs can be outside for up to five seconds after another program has removed the rules of the tunnel.
- Whoever saves the rules of the firewall while a block stands, for example with iptables-save, saves the block with them. Then
  it is back after each restart, also if it was lifted meanwhile. Save them only while no block stands.
- With "Some apps" a chosen program that ties itself to the network adapter (SO_BINDTODEVICE) gets past Tor. One that ties
  itself to an address is caught, but only with nftables.
- A virtual machine that is bridged to the network card is a computer of its own and goes out past Tor and past the block.
- Names that end in .local are asked in the home network and not in Tor.
- A network whose only server for names has an address that begins with fe80 gets no connection. OnionHop says that it failed.
- Without nftables and iptables there is no block, and a program that asks a server for names past the tunnel is not stopped.
- A service on this computer that asks for names in an encrypted way of its own, such as dnscrypt-proxy or unbound with DNS over
  TLS, gets no names from the tunnel. The tunnel does not start then, and OnionHop says that names do not come from it.
- If OnionHop runs as root in the home folder of a user and is killed there, the files that it has written stay with root.
  The next run as root gives them back.
- A container needs the rights `NET_ADMIN` and `SYS_PTRACE` and the device `/dev/net/tun`. OnionHop says when the second one is
  missing. Docker's own server for names (127.0.0.11) can ask from outside of the container. Then the container needs an
  ordinary one in `/etc/resolv.conf`.

## Rules

- Small and plain. No class above 600 lines. An interface only for two real implementations or for a fake at the edge of
  the system. No container for dependencies, no mediator, no settings that nobody asked for, nothing for later.
- Records and pure functions where possible. Time comes from a `TimeProvider`, chance from a `Random` that is passed in.
  No static fields that change, no `async void` outside of window events, no task that nobody waits for.
- `ConfigureAwait(false)` in Core, Tunnel, Platform and Helper.
- Only the helper changes the system or asks for administrator rights. An exception needs a line with its reason in
  `Guards/SystemChangeGuard.cs`.
- Whoever asks a website uses `Net/RouteClient.cs` and names the way: through Tor, through the proxy of the user, or
  directly. Nothing goes out by itself before Tor is connected, except what stands above under "A connection".
- `Log/Redactor.cs` has the only list of what no text may show: bridges, relays, addresses, names of websites and the folder
  of the user. `ThisComputer` cleans every line of the log with it, and `Reason` its detail. `EverySourceTests.cs` tries
  every source.
- Names that others rely on are in `src/OnionHop.Core/Contracts.cs`, for example files, pipes, rules and exit codes. Read
  who uses a name before you change it.
- A comment says why, not what. A lesson from an old bug gets a comment or a test name with its issue number.
- A test is named like a sentence and must be able to fail: break the code once and see it red.
- A test waits with `InTimeAsync` or `Patience.UntilAsync`, which name what they wait for. A clock that nobody moves is no
  limit. `NoStandstill.cs` ends whatever still waits after minutes. A server of a test is a `LocalService`.
- Texts and comments are plain English, without long dashes. No names of people, no real addresses: use the ranges for
  documentation, such as `192.0.2.1` and `2001:db8::1`.
- Actions in workflows are pinned by their hash.
