using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using FakeTor;
using FakeTor.Configuration;
using FakeTor.Scripts;

// The same command line as Tor, as far as OnionHop uses it, and "--script" in front of it. See README.md.
string? script = null;
if (args is ["--script", var name, ..])
{
    script = name;
    args = args[2..];
}

// OnionHop names a file here that does not exist, or else Tor would read the torrc-defaults of another Tor on the computer.
if (args is [.., "--defaults-torrc", var defaults] && !File.Exists(defaults))
    args = args[..^2];

switch (args)
{
    case ["--version"]:
        Console.WriteLine($"Tor version {new TorScript().Version}.");
        return 0;
    // Without arguments, but with what Tor tells a transport: a copy of this program that is called lyrebird.
    case ["--transport"]:
    case [] when Environment.GetEnvironmentVariable("TOR_PT_CLIENT_TRANSPORTS") is not null:
        return PretendTransport();
    case ["--mode", ..]:
        return await FakeArtiHop.RunAsync(args);
    case ["-f", "-"]:
        using (var input = new MemoryStream())
        {
            await Console.OpenStandardInput().CopyToAsync(input);
            return await RunAsync(input.ToArray());
        }
    case ["-f", var file] when File.Exists(file):
        return await RunAsync(await File.ReadAllBytesAsync(file));
    case ["-f", var missing]:
        Console.WriteLine($"[warn] Unable to open configuration file \"{missing}\".\n[err] Reading config failed--see warnings above.");
        return 1;
    default:
        Console.WriteLine("[err] FakeTor knows only -f, --defaults-torrc without a file, --version, --transport and --script.");
        return 1;
}

async Task<int> RunAsync(byte[] content)
{
    var encoding = FindEncoding();
    // Not StreamReader or File.ReadAllText: they would hide a byte order mark, and Tor stumbles over it.
    string torrc = encoding.GetString(content);
    await using var output = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true };
    await using var tor = FakeTorProcess.Start(torrc, FindScript(torrc), output: output);
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
    return await tor.Exited;

    void Stop(PosixSignalContext context)
    {
        context.Cancel = true;
        tor.Terminate();
    }
}

// Tor hands the bytes of a path to the system as they are. For Windows that is the old code page and not UTF-8, so a torrc in
// UTF-8 does not find a folder with a letter such as "ä" in its name.
static Encoding FindEncoding()
{
    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    return OperatingSystem.IsWindows() ? Encoding.GetEncoding(0) : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

TorScript FindScript(string torrc)
{
    if (script is not null)
        return ReadyScripts.ByName.TryGetValue(script, out var ready) ? ready : TorScript.FromJson(File.ReadAllText(script));
    // OnionHop starts Tor with a fixed command line, so a test can also leave the script in the data directory.
    string? folder = ConfigText.Read(torrc, _ => { })?.Find(line => line.Key.Equals("DataDirectory", StringComparison.OrdinalIgnoreCase)).Value;
    string file = Path.Combine(folder ?? "", "faketor.json");
    return File.Exists(file) ? TorScript.FromJson(File.ReadAllText(file)) : ReadyScripts.GoodDirectStart;
}

// Stands in for a pluggable transport: it says that all are ready and ends when Tor closes its input. As lyrebird does, it
// refuses a proxy that is given by its name, and one that does not take UDP if Snowflake is one of the kinds. Here none does.
static int PretendTransport()
{
    string[] names = (Environment.GetEnvironmentVariable("TOR_PT_CLIENT_TRANSPORTS") ?? "").Split(',');
    Console.WriteLine("VERSION 1");

    // A test can leave other words in the folder that a pluggable transport has for its state.
    string words = Path.Combine(Environment.GetEnvironmentVariable("TOR_PT_STATE_LOCATION") ?? "", "faketransport.txt");
    if (File.Exists(words))
    {
        string said = File.ReadAllText(words);
        Console.WriteLine(said);
        File.Delete(words);
        if (!said.EndsWith("END", StringComparison.Ordinal)) Console.In.ReadToEnd();
        return 0;
    }
    if (Environment.GetEnvironmentVariable("TOR_PT_PROXY") is { Length: > 0 } proxy)
    {
        // The signs that the language of lyrebird allows in a login. Everything else has to be escaped.
        if (!Regex.IsMatch(proxy, @"^[a-z0-9]+://(([\w.~!$&'()*+,;=:-]|%[0-9A-Fa-f]{2})+@)?[\w.\[\]:-]+$", RegexOptions.ECMAScript))
        {
            Console.WriteLine("PROXY-ERROR failed to parse proxy config: invalid userinfo");
            return 1;
        }
        if (!IPAddress.TryParse(new Uri(proxy).IdnHost, out _))
        {
            Console.WriteLine("PROXY-ERROR failed to parse proxy config: proxy URI has invalid host");
            return 1;
        }
        if (names.Contains("snowflake"))
        {
            Console.WriteLine("PROXY-ERROR proxy test failure:EOF");
            return 1;
        }
        Console.WriteLine("PROXY DONE");
    }
    foreach (string transport in names)
        Console.WriteLine($"CMETHOD {transport} socks5 127.0.0.1:1");
    Console.WriteLine("CMETHODS DONE");
    Console.In.ReadToEnd();
    return 0;
}
