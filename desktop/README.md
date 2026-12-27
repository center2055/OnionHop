# OnionHop V4

The new desktop program for Windows, Linux and macOS, written from scratch in C# on .NET 10 with Avalonia. It is not
finished. The program people use today is OnionHop 3 in the folder `OnionHop/`, which stays there until 4.0 is released.

## What lives where

| Folder | Content |
| --- | --- |
| `src/OnionHop.Tunnel` | Plan of the routes, configuration of sing-box, messages to the helper. Pure functions. |
| `src/OnionHop.Helper` | The only program that ever runs as administrator or root. Small on purpose. |
| `src/OnionHop.Core` | Connecting, bridges, Tor, settings, updates. Knows no window and no operating system. |
| `src/OnionHop.Platform` | What differs between Windows, Linux and macOS: system proxy, automatic start, list of apps. |
| `src/OnionHop.App` | The window. The file is still called `OnionHopV3`, because firewall rules and scripts of the users name it. |
| `src/OnionHop.Cli` | The command line. |
| `tests/OnionHop.Tests` | Tests of everything without a window. `Guards/` checks the rules below. |
| `tests/OnionHop.App.Tests` | Tests of the window, without showing one. |
| `tests/FakeTor` | A small stand-in for Tor, for tests from end to end. |
| `tools/OnionHop.Fetch` | Loads the bundled programs and checks them. |
| `docs/lessons.md` | What OnionHop 3 taught us, with issue numbers. Read the part you work on before you start. |
| `docs/old-bugs.md` | Known bugs of OnionHop 3 and what V4 does about them. |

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
in `Languages/en.json` and `de.json`, and the tests name what is missing.

`.github/workflows/desktop-app.yml` opens the real window on Windows and on a virtual desktop of Linux, connects with the
real Tor and ends the app in every way, also with a crash (`ci/app-windows.ps1`, `ci/app-linux.sh`). Start it by hand, or
push to a branch `ci/v4-app-*`. The run is always green, so read its summary, also for red tests, and look at its pictures.

The engines are tried with the real programs only on machines of GitHub: `.github/workflows/desktop-real-tor.yml` runs
`ci/real-tor.sh` when it is started by hand, or for a push to a branch `ci/v4-tor-*`.

## Rules

- Small and plain. No class above 600 lines. An interface only for two real implementations or for a fake at the edge of
  the system. No container for dependencies, no mediator, no settings that nobody asked for, nothing for later.
- Records and pure functions where possible. Time comes from a `TimeProvider`, chance from a `Random` that is passed in.
  No static fields that change, no `async void` outside of window events, no task that nobody waits for.
- `ConfigureAwait(false)` in Core, Tunnel, Platform and Helper.
- Only the helper changes the system or asks for administrator rights. An exception needs a line with its reason in
  `Guards/SystemChangeGuard.cs`.
- Names that others rely on are in `src/OnionHop.Core/Contracts.cs`, for example files, pipes, rules and exit codes. Read
  who uses a name before you change it.
- A comment says why, not what. A lesson from an old bug gets a comment or a test name with its issue number.
- A test is named like a sentence and must be able to fail: break the code once and see it red.
- Texts and comments are plain English, without long dashes. No names of people, no real addresses: use the ranges for
  documentation, such as `192.0.2.1` and `2001:db8::1`.
- Actions in workflows are pinned by their hash.
