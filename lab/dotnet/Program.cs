// Throwaway: Tor gets its whole configuration through standard input, from .NET.
// Starter <tor> <data folder> plain|bom
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

Console.OutputEncoding = new UTF8Encoding(false);
string tor = args[0], data = args[1];
bool bom = args[2] == "bom";
string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

// Tor for Windows opens files with the old 8 bit functions, so paths have to be written in the code page of the system.
Encoding paths = new UTF8Encoding(false);
if (OperatingSystem.IsWindows())
{
    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    paths = Encoding.GetEncoding(0, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
}

string torrc = string.Join('\n',
    "DisableNetwork 1",
    $"__OwningControllerProcess {Environment.ProcessId}",
    "__ReloadTorrcOnSIGHUP 0",
    "ControlPort 127.0.0.1:auto",
    $"HashedControlPassword {HashPassword(password)}",
    "SocksPort 127.0.0.1:auto",
    "ClientOnly 1",
    "Log notice stdout",
    "GeoIPFile geoip",
    "GeoIPv6File geoip6",
    $"DataDirectory {Quote(data)}") + "\n";

var start = new ProcessStartInfo(tor)
{
    WorkingDirectory = Path.GetDirectoryName(tor)!,
    UseShellExecute = false,
    CreateNoWindow = true,
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
    StandardInputEncoding = bom ? Encoding.UTF8 : paths,
    StandardOutputEncoding = Encoding.UTF8,
};
foreach (string a in new[] { "-f", "-", "--defaults-torrc", "none" }) start.ArgumentList.Add(a);
if (OperatingSystem.IsLinux()) start.Environment["LD_LIBRARY_PATH"] = start.WorkingDirectory;

using var process = Process.Start(start)!;
if (bom)
{
    process.StandardInput.BaseStream.Write(Encoding.UTF8.GetPreamble());
    process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(torrc));
}
else
{
    process.StandardInput.Write(torrc);
}
process.StandardInput.Close();            // Tor waits for the end of the input

int port = 0;
var portKnown = new TaskCompletionSource<int>();
_ = Task.Run(async () =>
{
    while (await process.StandardOutput.ReadLineAsync() is { } line)
    {
        Console.WriteLine(line);
        var m = Regex.Match(line, @"Opened Control listener connection \(ready\) on 127\.0\.0\.1:(\d+)");
        if (m.Success) portKnown.TrySetResult(int.Parse(m.Groups[1].Value));
    }
    portKnown.TrySetResult(0);
});
port = await portKnown.Task.WaitAsync(TimeSpan.FromSeconds(20));
if (port == 0)
{
    await process.WaitForExitAsync();
    Console.WriteLine($"RESULT Tor ended with code {process.ExitCode} before the control port opened");
    return;
}

using var client = new TcpClient("127.0.0.1", port);
using var reader = new StreamReader(client.GetStream(), new UTF8Encoding(false));
async Task<string> Ask(string text)
{
    await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"));
    string? line, all = "";
    do { line = await reader.ReadLineAsync(); all += line + "\n"; } while (line is { Length: > 3 } && line[3] != ' ');
    return all;
}
string login = (await Ask($"AUTHENTICATE \"{password}\""))[..3];
string take = (await Ask("TAKEOWNERSHIP"))[..3];
string on = (await Ask("SETCONF DisableNetwork=0"))[..3];
int percent = 0;
var clock = Stopwatch.StartNew();
while (percent < 100 && clock.Elapsed < TimeSpan.FromSeconds(90))
{
    var m = Regex.Match(await Ask("GETINFO status/bootstrap-phase"), @"PROGRESS=(\d+)");
    percent = m.Success ? int.Parse(m.Groups[1].Value) : percent;
    await Task.Delay(300);
}
string country = Regex.Match(await Ask("GETINFO ip-to-country/8.8.8.8"), "=(\\w+)").Groups[1].Value;
client.Close();                            // the owning connection ends: Tor has to end too
bool ended = process.WaitForExit(20000);
Console.WriteLine($"RESULT login={login} takeownership={take} network={on} bootstrap={percent} after {clock.Elapsed.TotalSeconds:F0} s, geoip={country}, Tor ended after the control connection closed: {ended}");
if (!ended) process.Kill(true);

static string Quote(string path) => "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

static string HashPassword(string password)
{
    byte[] salt = RandomNumberGenerator.GetBytes(8), block = [.. salt, .. Encoding.UTF8.GetBytes(password)];
    const byte Count = 0x60;
    int left = (16 + (Count & 15)) << ((Count >> 4) + 6);
    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    while (left > 0) { int n = Math.Min(left, block.Length); sha.AppendData(block, 0, n); left -= n; }
    return "16:" + Convert.ToHexString(salt) + "60" + Convert.ToHexString(sha.GetHashAndReset());
}
