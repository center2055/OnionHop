// The "other program" of experiment E2. It has nothing to do with OnionHop and tries to get out all the time.
//
//   marker send --log <file> --seconds <n> --own4 <address of the real adapter> [--own6 <address>] --dns <server> --router <address>
//   marker hold --log <file> --seconds <n>       connections that are open before the block and stay in use
//   marker page --log <file> --seconds <n>       a normal program that knows nothing of a proxy asks Tor's own check page
//   marker socks --log <file> --seconds <n> --port <n> [--when <file>]   asks the same page through a SOCKS port, a new try
//                every second. With a file: only after this file was written, until one try that began later has worked
//   marker reach --to <address> --port <n>       one connection, says how it went
//   marker owners --log <file> --seconds <n>     which program owns which port (needs administrator rights)
//
// The next ones are for "the tunnel program takes the wrong program for the sender". The first two also run under the path
// of a program that the tunnel lets out.
//   marker flood --log <file> --seconds <n> --kind six|four|own|churn --own4 <address of the tunnel>   keeps many UDP sockets
//   marker session --log <file> --first <port> --count <n> [--live <address> --live-port <n>]   one packet from each of these
//                ports, to nobody or to a server that answers
//   marker strangers --log <file> --ports <log of flood> --own4 <address of the tunnel> --kind <as flood> --count <n>
//   marker reuse --log <file> --first <port> --count <n>                   later, from the same ports to another target
//   marker mixed --log <file> --first <port> --live <address> --live-port <n> --count <n>   one socket, first to a server
//                that a rule lets out, then to another target
//   marker tcp --log <file> --first <port> --count <n> --to <port>   connections from these ports, also when another program
//                is using them at this moment
//   marker table --program <name> --own4 <address of the tunnel> --real4 <address of the adapter>      its UDP sockets, counted
//
// Every kind has its own port, so that the capture can tell them apart. 203.0.113.0/24 and 2001:db8::/32 are
// documentation ranges, nobody is there. Names end in .example, which nobody can own.
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

var options = new Dictionary<string, string>();
for (var i = 1; i + 1 < args.Length; i += 2) { options[args[i][2..]] = args[i + 1]; }
var log = options.GetValueOrDefault("log", "");
var end = DateTime.UtcNow.AddSeconds(int.Parse(options.GetValueOrDefault("seconds", "5")));
switch (args[0])
{
    case "send": await Send(); break;
    case "hold": await Hold(); break;
    case "owners": Owners(); break;
    case "page": await Page(); break;
    case "socks": await Socks(); break;
    case "reach": await Reach(); break;
    case "flood": Flood(); break;
    case "session": Session(); break;
    case "strangers": Strangers(); break;
    case "reuse": Reuse(); break;
    case "mixed": Mixed(); break;
    case "tcp": TcpPorts(); break;
    case "table": Table(); break;
}

return 0;

async Task Send()
{
    var target4 = IPAddress.Parse("203.0.113.77");
    var target6 = IPAddress.Parse("2001:db8:77::77");
    var own4 = IPAddress.Parse(options["own4"]);
    var own6 = options.TryGetValue("own6", out var text6) ? IPAddress.Parse(text6) : null;
    var server = IPAddress.Parse(options["dns"]);
    var router = IPAddress.Parse(options["router"]);
    var counts = new ConcurrentDictionary<string, int>();
    var payload = Encoding.ASCII.GetBytes("ONIONHOP-MARKER-PACKET");
    var oldSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    oldSocket.Connect(target4, 20004);

    var kinds = new List<Task>
    {
        Repeat("tcp4", 100, _ => Tcp(target4, 20001, null)),
        Repeat("tcp4-bound", 100, _ => Tcp(target4, 20002, own4)),
        Repeat("udp4", 100, _ => Udp(target4, 20003, null, payload)),
        Repeat("udp4-old", 100, async _ => await oldSocket.SendAsync(payload)),
        Repeat("udp4-bound", 100, _ => Udp(target4, 20005, own4, payload)),
        Repeat("ping4", 200, async _ => Expect(await new Ping().SendPingAsync(target4, 150))),
        Repeat("dns-raw", 100, n => Udp(target4, 53, null, Question($"q{n}.raw.onionhop-marker.example"))),
        Repeat("dns-system", 200, n => SystemName($"q{n}x{Random.Shared.Next()}.sys.onionhop-marker.example")),
        Repeat("dns-server", 100, n => Udp(server, 53, null, Question($"q{n}.srv.onionhop-marker.example"))),
        Repeat("dns-server-bound", 100, n => Udp(server, 53, own4, Question($"q{n}.bnd.onionhop-marker.example"))),
        Repeat("lan-tcp", 200, _ => Tcp(router, 20011, null)),
        Repeat("lan-udp", 100, _ => Udp(router, 20012, null, payload)),
        Repeat("lan-dns", 100, n => Udp(router, 53, null, Question($"q{n}.lan.onionhop-marker.example"))),
        Repeat("lan-853-tcp", 200, _ => Tcp(router, 853, null)),
        Repeat("lan-853-udp", 100, _ => Udp(router, 853, null, payload)),
        // An address out of the range of the fake addresses that a program still remembers.
        Repeat("fake6", 100, _ => Udp(IPAddress.Parse("fd6f:6e69:6f6e:9::77"), 20010, null, payload)),
        Repeat("tcp6", 100, _ => Tcp(target6, 20006, null)),
        Repeat("udp6", 100, _ => Udp(target6, 20007, null, payload)),
    };
    if (own6 is not null)
    {
        kinds.Add(Repeat("tcp6-bound", 100, _ => Tcp(target6, 20008, own6)));
        kinds.Add(Repeat("udp6-bound", 100, _ => Udp(target6, 20009, own6, payload)));
    }

    await using var writer = new StreamWriter(log) { AutoFlush = true };
    while (DateTime.UtcNow < end)
    {
        await Task.Delay(1000);
        var now = new SortedDictionary<string, int>(counts.ToArray().ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal);
        foreach (var key in now.Keys) { counts.AddOrUpdate(key, 0, (_, old) => old - now[key]); }
        await writer.WriteLineAsync($"{Unix():F3} {JsonSerializer.Serialize(now)}");
    }

    async Task Repeat(string kind, int milliseconds, Func<int, Task> work)
    {
        for (var n = 0; DateTime.UtcNow < end; n++)
        {
            var number = n;
            _ = Task.Run(async () =>
            {
                string result;
                try { await work(number); result = "went"; }
                catch (OperationCanceledException) { result = "no-answer"; }
                catch (SocketException e) { result = $"error-{e.SocketErrorCode}"; }
                catch (PingException e) { result = $"error-{(e.InnerException as SocketException)?.SocketErrorCode.ToString() ?? e.InnerException?.Message ?? e.Message}"; }
                catch (InvalidOperationException e) { result = $"error-{e.Message}"; }
                counts.AddOrUpdate($"{kind}:{result}", 1, (_, old) => old + 1);
            });
            await Task.Delay(milliseconds);
        }
    }
}

static async Task Tcp(IPAddress to, int port, IPAddress? from)
{
    using var socket = new Socket(to.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
    if (from is not null) { socket.Bind(new IPEndPoint(from, 0)); }
    using var limit = new CancellationTokenSource(400);
    await socket.ConnectAsync(new IPEndPoint(to, port), limit.Token);
}

static async Task Udp(IPAddress to, int port, IPAddress? from, byte[] data)
{
    using var socket = new Socket(to.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
    if (from is not null) { socket.Bind(new IPEndPoint(from, 0)); }
    await socket.SendToAsync(data, new IPEndPoint(to, port));
}

static async Task SystemName(string name)
{
    using var limit = new CancellationTokenSource(1500);
    await Dns.GetHostAddressesAsync(name, limit.Token);
}

static void Expect(PingReply reply)
{
    if (reply.Status is not (IPStatus.Success or IPStatus.TimedOut)) { throw new InvalidOperationException(reply.Status.ToString()); }
}

static byte[] Question(string name)
{
    var packet = new List<byte> { (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256), 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
    foreach (var label in name.Split('.'))
    {
        packet.Add((byte)label.Length);
        packet.AddRange(Encoding.ASCII.GetBytes(label));
    }

    packet.AddRange([0, 0, 1, 0, 1]);
    return [.. packet];
}

static double Unix() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

// A TCP and a UDP connection to a public DNS server, opened once. A question four times a second, answers are counted.
async Task Hold()
{
    var server = new IPEndPoint(IPAddress.Parse("1.1.1.1"), 53);
    await using var writer = new StreamWriter(log) { AutoFlush = true };
    var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
    var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    // This one says something only every 8 seconds: the block comes while it is quiet.
    var idle = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
    await tcp.ConnectAsync(server);
    await udp.ConnectAsync(server);
    await idle.ConnectAsync(server);
    await Task.WhenAll(Use(tcp, "tcp", true, 250), Use(udp, "udp", false, 250), Use(idle, "idle", true, 8000));

    async Task Use(Socket socket, string kind, bool prefix, int pause)
    {
        var received = 0;
        _ = Task.Run(async () =>
        {
            var buffer = new byte[4096];
            while (true)
            {
                try
                {
                    var size = await socket.ReceiveAsync(buffer);
                    if (size == 0) { Say($"{kind} closed-by-server"); return; }
                    Interlocked.Increment(ref received);
                }
                catch (SocketException e) { Say($"{kind} receive-error {e.SocketErrorCode}"); if (prefix) { return; } await Task.Delay(100); }
            }
        });
        var broken = false;
        for (var n = 0; DateTime.UtcNow < end; n++)
        {
            var question = Question($"q{n}{kind}.{(pause > 1000 ? "idle" : "hold")}.onionhop-marker.example");
            if (prefix) { question = [(byte)(question.Length >> 8), (byte)question.Length, .. question]; }
            if (!broken)
            {
                try { await socket.SendAsync(question); }
                catch (SocketException e) { Say($"{kind} send-error {e.SocketErrorCode}"); broken = prefix; }
            }

            await Task.Delay(pause);
            if (pause > 1000 || n % 4 == 3) { Say($"{kind} answers {Interlocked.Exchange(ref received, 0)}"); }
        }
    }

    void Say(string text) { lock (writer) { writer.WriteLine($"{Unix():F3} {text}"); } }
}

async Task Socks()
{
    var writer = TextWriter.Synchronized(new StreamWriter(log) { AutoFlush = true });
    var answered = 0L;
    while (DateTime.UtcNow < end)
    {
        if (options.TryGetValue("when", out var when) && (!File.Exists(when) || File.GetLastWriteTimeUtc(when).Ticks < Interlocked.Read(ref answered)))
        {
            await Task.Delay(100);
            continue;
        }

        _ = Task.Run(async () =>
        {
            var began = DateTime.UtcNow.Ticks;
            using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{options["port"]}"), UseProxy = true };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
            var from = Unix();
            var result = "failed";
            try { if ((await client.GetStringAsync("https://check.torproject.org/api/ip")).Contains("\"IsTor\":true", StringComparison.Ordinal)) { result = "tor"; } }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            if (result == "tor" && began > Interlocked.Read(ref answered)) { Interlocked.Exchange(ref answered, began); }
            writer.WriteLine($"{from:F3} {Unix():F3} {result}");
        });
        await Task.Delay(1000);
    }
}

async Task Reach()
{
    using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    using var limit = new CancellationTokenSource(4000);
    try { await socket.ConnectAsync(IPAddress.Parse(options["to"]), int.Parse(options["port"]), limit.Token); Console.WriteLine("connected"); }
    catch (SocketException e) { Console.WriteLine($"error {e.SocketErrorCode}"); }
    catch (OperationCanceledException) { Console.WriteLine("no answer"); }
}

static Socket Udp4(IPAddress address, int port)
{
    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    socket.Bind(new IPEndPoint(address, port));
    return socket;
}

// Thread.Sleep is up to 15 ms late on Windows.
static void Pause(int milliseconds)
{
    var watch = System.Diagnostics.Stopwatch.StartNew();
    while (watch.ElapsedMilliseconds < milliseconds) { Thread.SpinWait(50); }
}

static int PortOf(Socket socket) => ((IPEndPoint)socket.LocalEndPoint!).Port;

// Bridge programs, games and browsers keep many UDP sockets open. This one keeps a lot of them, or changes them all the time.
void Flood()
{
    var kind = options["kind"];
    var own = IPAddress.Parse(options["own4"]);
    Socket New()
    {
        if (kind != "six") { return Udp4(kind == "own" ? own : IPAddress.Any, 0); }
        var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = false };
        socket.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
        return socket;
    }

    var sockets = new Queue<Socket>();
    for (var i = 0; i < (kind == "churn" ? 400 : 4000); i++) { sockets.Enqueue(New()); }
    File.WriteAllText(log, string.Join(' ', sockets.Select(PortOf)) + "\nready");
    while (DateTime.UtcNow < end)
    {
        if (kind != "churn") { Thread.Sleep(100); continue; }
        sockets.Dequeue().Dispose();
        sockets.Enqueue(New());
    }
}

void Session()
{
    var live = options.ContainsKey("live");
    var target = live ? Live() : new IPEndPoint(IPAddress.Parse("203.0.113.77"), 20038);
    var (sent, answers) = (0, 0);
    for (var i = 0; i < int.Parse(options["count"]); i++)
    {
        try
        {
            using var socket = Udp4(IPAddress.Any, int.Parse(options["first"]) + i);
            socket.SendTo(live ? Hello() : Encoding.ASCII.GetBytes($"ONIONHOP-SESSION-{i}"), target);
            sent++;
            if (live && Answered(socket)) { answers++; }
            if (!live) { Thread.Sleep(60); }   // closed at once, the tunnel program would find no owner and open no session
        }
        catch (SocketException) { }

        Pause(10);
    }

    File.WriteAllText(log, $"sent {sent}, answers {answers}\ndone");
}

IPEndPoint Live() => new(IPAddress.Parse(options["live"]), int.Parse(options["live-port"]));

// The question "which address do you see?" that every program for calls asks (STUN).
static byte[] Hello()
{
    var packet = new byte[20];
    Random.Shared.NextBytes(packet);
    new byte[] { 0, 1, 0, 0, 0x21, 0x12, 0xa4, 0x42 }.CopyTo(packet, 0);
    return packet;
}

static bool Answered(Socket socket)
{
    socket.ReceiveTimeout = 500;
    try { return socket.Receive(new byte[1500]) > 0; }
    catch (SocketException) { return false; }
}

// Packets and questions of an ordinary program. No rule lets them out, so each one that is seen outside was taken for one of
// Tor's programs.
void Strangers()
{
    var target = IPAddress.Parse("203.0.113.77");
    var own = IPAddress.Parse(options["own4"]);
    var count = int.Parse(options["count"]);
    var ports = File.ReadAllText(options["ports"]).Split('\n')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
    var taken = ports.ToHashSet();
    var kept = new List<Socket>();
    var said = new List<string>();
    // Any port, socket closed at once, then the same with sockets that stay open. After that the same port that the other
    // program has, which an ordinary program only gets if it asks for this very port.
    foreach (var (name, port, label, same, close) in new[] { ("gone", 20031, "gon", false, true), ("open", 20032, "opn", false, false), ("same open", 20033, "sam", true, false), ("same gone", 20034, "sag", true, true) })
    {
        var (sent, refused, met) = (0, 0, 0);
        var first = name == "same gone" ? 2 * count : 0;   // the ports before that are still held by this program itself
        for (var i = 0; i < count && (!same || first + (2 * i) + 1 < ports.Length); i++)
        {
            foreach (var question in new[] { false, true })
            {
                Socket socket;
                try { socket = same ? Udp4(options["kind"] == "own" ? IPAddress.Any : own, ports[first + (2 * i) + (question ? 1 : 0)]) : Udp4(IPAddress.Any, 0); }
                catch (SocketException) { refused++; continue; }
                if (taken.Contains(PortOf(socket))) { met++; }
                try { socket.SendTo(question ? Question($"q{i}.{label}.onionhop-marker.example") : Encoding.ASCII.GetBytes($"ONIONHOP-STRANGER-{name}-{i}"), new IPEndPoint(target, question ? 53 : port)); sent++; }
                catch (SocketException) { refused++; }
                if (close) { socket.Dispose(); } else { kept.Add(socket); }
                Pause(3);
            }
        }

        said.Add($"{name}: sent {sent}, refused {refused}, port also held by the other program {met}");
    }

    // TCP: a connection that is given up as soon as its first packet is out.
    for (var i = 0; i < count; i++)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
        try { socket.Connect(new IPEndPoint(target, 20035)); } catch (SocketException) { }
        Pause(3);
    }

    Thread.Sleep(500);
    File.WriteAllText(log, string.Join("; ", said) + "\ndone");
}

void Reuse()
{
    var target = IPAddress.Parse("203.0.113.77");
    var (sent, refused) = (0, 0);
    for (var i = 0; i < int.Parse(options["count"]); i++)
    {
        try
        {
            using var socket = Udp4(IPAddress.Any, int.Parse(options["first"]) + i);
            socket.SendTo(Encoding.ASCII.GetBytes($"ONIONHOP-REUSE-{i}"), new IPEndPoint(target, 20040));
            socket.SendTo(Question($"q{i}.reu.onionhop-marker.example"), new IPEndPoint(target, 53));
            Thread.Sleep(3);
            sent++;
        }
        catch (SocketException) { refused++; }
    }

    File.WriteAllText(log, $"sent {sent}, refused {refused}\ndone");
}

// What a browser does for a video call: one socket talks to many servers. Here a rule lets the first one out directly.
void Mixed()
{
    var target = IPAddress.Parse("203.0.113.77");
    var answers = 0;
    for (var i = 0; i < int.Parse(options["count"]); i++)
    {
        using var live = Udp4(IPAddress.Any, int.Parse(options["first"]) + i);
        using var dead = Udp4(IPAddress.Any, int.Parse(options["first"]) + 500 + i);
        live.SendTo(Hello(), Live());
        dead.SendTo(Encoding.ASCII.GetBytes($"ONIONHOP-FAR-{i}"), new IPEndPoint(IPAddress.Parse("192.168.77.77"), 20039));
        if (Answered(live)) { answers++; }
        try
        {
            live.SendTo(Encoding.ASCII.GetBytes($"ONIONHOP-LIVE-OUT-{i}"), new IPEndPoint(target, 20036));
            live.SendTo(Question($"q{i}.mix.onionhop-marker.example"), new IPEndPoint(target, 53));
            dead.SendTo(Encoding.ASCII.GetBytes($"ONIONHOP-FAR-OUT-{i}"), new IPEndPoint(target, 20037));
        }
        catch (SocketException) { }

        Pause(10);
    }

    File.WriteAllText(log, $"answers {answers}\ndone");
}

// Windows gives a port that is in use to a second program only if both ask for it with "reuse address".
void TcpPorts()
{
    var kept = new List<Socket>();
    var refused = 0;
    for (var i = 0; i < int.Parse(options["count"]); i++)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try { socket.Bind(new IPEndPoint(IPAddress.Any, int.Parse(options["first"]) + i)); }
        catch (SocketException) { refused++; continue; }
        try { socket.Connect(new IPEndPoint(IPAddress.Parse("203.0.113.77"), int.Parse(options["to"]))); }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { }
        catch (SocketException) { refused++; }
        kept.Add(socket);
    }

    File.WriteAllText(log, $"tried {kept.Count}, refused {refused}\ndone");
    Thread.Sleep(4000);
    GC.KeepAlive(kept);
}

void Table()
{
    var pids = System.Diagnostics.Process.GetProcessesByName(options["program"]).Select(p => p.Id).ToHashSet();
    var rows = Tables.Read().Where(row => row.Kind == "udp" && pids.Contains(row.Pid)).ToList();
    string Where(string address) => address == options["own4"] ? "address of the tunnel" : address == options["real4"] ? "address of the real adapter"
        : address == "0.0.0.0" ? "any IPv4" : address == "::" ? "any IPv6" : IPAddress.IsLoopback(IPAddress.Parse(address)) ? "loopback" : address.Contains(':') ? "another IPv6" : "another IPv4";
    Console.WriteLine($"{pids.Count} processes, {rows.Count} UDP sockets: {string.Join(", ", rows.GroupBy(row => Where(row.Address)).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"))}");
}

// A new connection each time. The page answers whether the request came out of Tor.
async Task Page()
{
    await using var writer = new StreamWriter(log) { AutoFlush = true };
    while (DateTime.UtcNow < end)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.Zero, ConnectTimeout = TimeSpan.FromSeconds(15) };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        var from = Unix();
        string result;
        try
        {
            var text = await client.GetStringAsync("https://check.torproject.org/api/ip");
            result = text.Contains("\"IsTor\":true", StringComparison.Ordinal) ? "tor" : "NOT-TOR";
        }
        catch (HttpRequestException e) { result = $"failed {(e.InnerException as SocketException)?.SocketErrorCode.ToString() ?? e.HttpRequestError.ToString()}"; }
        catch (TaskCanceledException) { result = "failed timeout"; }
        await writer.WriteLineAsync($"{from:F3} {Unix():F3} {result}");
        await Task.Delay(result == "tor" ? 5000 : 1000);
    }
}

// Every 50 ms: protocol, local port and program of every socket. Later this names the owner of each captured packet.
void Owners()
{
    using var writer = new StreamWriter(log) { AutoFlush = true };
    var names = new Dictionary<int, string>();
    var last = new Dictionary<(string, string, int), string>();
    while (DateTime.UtcNow < end)
    {
        var now = new HashSet<(string, string, int)>();
        foreach (var (kind, address, port, pid) in Tables.Read())
        {
            if (!names.TryGetValue(pid, out var name))
            {
                try { name = System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch (ArgumentException) { name = "gone"; }
                names[pid] = name;
            }

            now.Add((kind, address, port));
            if (!last.TryGetValue((kind, address, port), out var before) || before != name)
            {
                last[(kind, address, port)] = name;
                writer.WriteLine($"{Unix():F3} {kind} {address} {port} {name.Replace(' ', '_')}");
            }
        }

        foreach (var old in last.Keys.Where(key => !now.Contains(key)).ToList())
        {
            last.Remove(old);
            writer.WriteLine($"{Unix():F3} {old.Item1} {old.Item2} {old.Item3} -");
        }

        Thread.Sleep(50);
    }
}

internal static partial class Tables
{
    [LibraryImport("iphlpapi.dll")] private static partial uint GetExtendedTcpTable(nint table, ref uint size, int order, uint family, int tableClass, uint reserved);
    [LibraryImport("iphlpapi.dll")] private static partial uint GetExtendedUdpTable(nint table, ref uint size, int order, uint family, int tableClass, uint reserved);

    public static List<(string Kind, string Address, int Port, int Pid)> Read()
    {
        var found = new List<(string, string, int, int)>();
        // Row size, offset of address, port and process of MIB_TCPROW_OWNER_PID, MIB_TCP6ROW_OWNER_PID, MIB_UDPROW_OWNER_PID, MIB_UDP6ROW_OWNER_PID.
        Add("tcp", true, 2, 24, 4, 8, 20);
        Add("tcp", true, 23, 56, 0, 20, 52);
        Add("udp", false, 2, 12, 0, 4, 8);
        Add("udp", false, 23, 28, 0, 20, 24);
        return found;

        void Add(string kind, bool tcp, uint family, int row, int addressAt, int portAt, int pidAt)
        {
            uint size = 0;
            _ = tcp ? GetExtendedTcpTable(0, ref size, 0, family, 5, 0) : GetExtendedUdpTable(0, ref size, 0, family, 1, 0);
            size += 8192;
            var memory = Marshal.AllocHGlobal((int)size);
            try
            {
                if ((tcp ? GetExtendedTcpTable(memory, ref size, 0, family, 5, 0) : GetExtendedUdpTable(memory, ref size, 0, family, 1, 0)) != 0) { return; }
                var count = Marshal.ReadInt32(memory);
                for (var i = 0; i < count; i++)
                {
                    var at = memory + 4 + i * row;
                    var port = (Marshal.ReadByte(at + portAt) << 8) | Marshal.ReadByte(at + portAt + 1);
                    var address = new byte[family == 2 ? 4 : 16];
                    Marshal.Copy(at + addressAt, address, 0, address.Length);
                    found.Add((kind, new IPAddress(address).ToString(), port, Marshal.ReadInt32(at + pidAt)));
                }
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
    }
}
