using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace FakeTor;

/// <summary>
/// A stand-in for ArtiHop 0.4: the same arguments, lines and control commands, and a SOCKS port that carries nothing. The
/// file artihop.script in the work folder can name other lines for the start. "exit 3" in it ends the program.
/// </summary>
internal static partial class FakeArtiHop
{
    private static readonly IReadOnlyList<string> GoodStart =
    [
        "INFO artihop::tor_client: bootstrap progress: 0%: connecting to the internet; directory is fetching a consensus percent=0",
        "INFO artihop::tor_client: bootstrap progress: 15%: connecting successfully; directory is fetching a consensus percent=15",
        "INFO artihop::tor_client: bootstrap progress: 45%: connecting successfully; directory is fetching microdescriptors (0/9000) percent=45",
        "INFO artihop::tor_client: bootstrap progress: 100%: connecting successfully; directory is usable, fresh until 2038-01-01 percent=100",
        "INFO artihop: Tor client bootstrapped",
    ];

    public static async Task<int> RunAsync(string[] args)
    {
        var options = args.Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
        string config = await File.ReadAllTextAsync(options["--bridges-config"]);
        foreach (Match folder in Folder().Matches(config))
            Remember(folder.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal));
        Console.WriteLine($"INFO artihop: starting ArtiHop version=\"0.4.0\" mode={options["--mode"]} socks={options["--socks"]} bridges={config.Contains("[bridges]", StringComparison.Ordinal)}");

        foreach (string line in File.Exists("artihop.script") ? await File.ReadAllLinesAsync("artihop.script") : GoodStart)
        {
            if (line.Split(' ') is ["exit", var code])
                return int.Parse(code, System.Globalization.CultureInfo.InvariantCulture);
            Console.WriteLine(line);
        }

        using var socks = new TcpListener(IPEndPoint.Parse(options["--socks"]));
        using var control = new TcpListener(IPEndPoint.Parse(options["--control"]));
        socks.Start();
        control.Start();
        Console.WriteLine($"INFO artihop::proxy: SOCKS5 listener ready actual_addr={socks.LocalEndpoint}");
        Console.WriteLine($"INFO artihop::control: control listener ready addr={control.LocalEndpoint}");
        while (true)
        {
            using var client = await control.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream());
            string command = await reader.ReadLineAsync() ?? "";
            Console.WriteLine($"INFO artihop::control: {command}");
            bool known = command is "NEWNYM" or "PING" || command.StartsWith("EXITCOUNTRY ", StringComparison.Ordinal) && command != "EXITCOUNTRY zz";
            await client.GetStream().WriteAsync(known ? "OK\n"u8.ToArray() : "ERR not a two-letter country code or auto\n"u8.ToArray());
        }
    }

    /// <summary>So a test sees what stays from one start to the next.</summary>
    private static void Remember(string folder)
    {
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, "starts"), "x");
    }

    [GeneratedRegex("""_dir = \{ literal = "(.*)" \}""")]
    private static partial Regex Folder();
}
