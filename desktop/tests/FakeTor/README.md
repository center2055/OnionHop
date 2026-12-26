# FakeTor

A stand-in for Tor in tests. It reads a real torrc, opens the same ports, speaks SOCKS5 and the control protocol of Tor 0.4.9.18 word for word, and plays a script. It never leaves this computer: a script leads names to local test servers, and everything else is refused.

In a test:

```csharp
var script = ReadyScripts.GoodDirectStart
    .Reaches("example.org", server.EndPoint)
    .With(new TorSite("slow.example") { Server = server.EndPoint, BytesPerSecond = 1000 })
    .With(new ScriptedAnswer("GETINFO version", "250-ver", ThenClose: true));
await using var tor = FakeTorProcess.Start(torrc, script, clock);
```

The ports are open when `Start` returns (`SocksPort`, `ControlPort`). `Requests` has every name or address, port and login that an app sent. `PlayAsync(...)` plays more steps at once, for example `new Crash(1)`. `Exited` gives the exit code: a torrc that Tor refuses gives 1, and `LogLines` has the reason in Tor's words. With a `FakeTimeProvider` no pause costs real time.

`ReadyScripts` has the usual cases: GoodDirectStart, GoodBridgeStart, SlowButGood, StuckAt10, StuckAt50, ClockWrong, BridgeRefused, DiesDuringStart, DiesWhileConnected. `ScriptStep.cs` lists the steps for your own.

As a program it is started as OnionHop starts Tor: `-f - --defaults-torrc none`, or `-f <file>`. The torrc needs the bytes that Tor needs, so on Windows a path with letters outside of ASCII works only in the old code page and not in UTF-8. The script comes from `--script <name or JSON file>` in front of that, or from the file `faketor.json` in the DataDirectory, or else it is GoodDirectStart. `requestFile` in the script names a file for the requests; while FakeTor runs, open it with `FileShare.ReadWrite`. `FakeTor --transport` stands in for a pluggable transport. So does a copy of the program under another name such as lyrebird, if it is started without arguments as Tor starts one. With the arguments of ArtiHop it plays ArtiHop (`FakeArtiHop.cs`).

On purpose it is not Tor in these points: it needs a DataDirectory, it listens only on 127.0.0.1 or ::1 (a second SocksPort line for the home network gets a free port there), it speaks no SOCKS4, it opens no HTTPTunnelPort or DNSPort and does not act on IsolateDestAddr and similar flags (it says both in the log), transports are started only with `StartsTransports` and carry no bytes, an .onion name is a name like any other, and signals other than NEWNYM, SHUTDOWN, HALT and their second names do nothing. A SOCKS port that was lost because its new number was in use stays closed, a real Tor tries again every minute. For a control command that it does not know, use a `ScriptedAnswer`.
