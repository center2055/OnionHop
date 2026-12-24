// The traffic block of OnionHop for Windows, as a console program for experiment E2.
//
//   block on --program <path> [--adapter <name>] [--local-network] [--lab-program <path>]... [--no-forward-filter] [--never <range>]... [--stay]
//   block off
//   block status
//   block watchdog --after <seconds>        (only for the experiment)
//   block damage                            (only for the experiment: deletes one filter, so that status has something to find)
//
// Exit codes: 0 = the block is on and complete (on, status) or off (off), 1 = error, 3 = the block is off, 4 = something is missing or changed.
using OnionHop.Lab.Block;

if (Environment.GetEnvironmentVariable("ONIONHOP_DISPOSABLE_MACHINE") != "1")
{
    Console.Error.WriteLine("This program closes the network of the computer. It only runs on throwaway test machines.");
    return 1;
}

try
{
    switch (args.FirstOrDefault())
    {
        case "on":
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var request = ReadRequest(args[1..]);
            using var engine = new FilterEngine();
            engine.TurnOn(request);
            Console.WriteLine($"set in {watch.ElapsedMilliseconds} ms at {DateTime.UtcNow:O}");
            var code = Print(engine.Read());
            if (args.Contains("--stay"))
            {
                Console.WriteLine("staying");
                Thread.Sleep(Timeout.Infinite);
            }

            return code;
        }

        case "off":
        {
            using var engine = new FilterEngine();
            engine.TurnOff();
            Console.WriteLine($"removed at {DateTime.UtcNow:O}");
            return Print(engine.Read()) == 3 ? 0 : 1;
        }

        case "status":
        {
            using var engine = new FilterEngine();
            return Print(engine.Read());
        }

        case "damage":
        {
            using var engine = new FilterEngine();
            engine.DeleteOneForTest();
            return Print(engine.Read());
        }

        case "watchdog":
        {
            Thread.Sleep(TimeSpan.FromSeconds(int.Parse(args[2])));
            using var engine = new FilterEngine();
            var wasOn = engine.Read().State != BlockState.Off;
            engine.TurnOff();
            Console.WriteLine($"watchdog at {DateTime.UtcNow:O}: {(wasOn ? "REMOVED a block that was still on" : "nothing was left")}");
            return 0;
        }

        default:
            Console.Error.WriteLine("block on | off | status | watchdog");
            return 1;
    }
}
catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or ArgumentException or FormatException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static BlockRequest ReadRequest(string[] args)
{
    string? program = null;
    ulong luid = 0;
    var local = false;
    var forwarded = true;
    var lab = new List<string>();
    var never = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--program": program = Path.GetFullPath(args[++i]); break;
            case "--adapter":
                luid = FilterEngine.FindAdapter(args[++i]);
                if (luid == 0) { throw new ArgumentException($"There is no adapter named {args[i]}."); }
                break;
            case "--local-network": local = true; break;
            case "--lab-program": lab.Add(Path.GetFullPath(args[++i])); break;
            case "--never": never.Add(args[++i]); break;
            case "--no-forward-filter": forwarded = false; break;
            case "--stay": break;
            default: throw new ArgumentException($"Unknown option {args[i]}.");
        }
    }

    return new BlockRequest(program ?? throw new ArgumentException("--program is missing."), luid, local, [.. lab], forwarded, [.. never]);
}

static int Print(BlockReport report)
{
    Console.WriteLine($"state={report.State} filters={report.Found}/{report.Expected}");
    if (report.Request is { } request)
    {
        Console.WriteLine($"program={request.Program} adapter=0x{request.TunnelLuid:x} local-network={request.AllowLocalNetwork} forward-filter={request.FilterForwarded} lab-programs={request.LabPrograms.Length}");
    }

    foreach (var difference in report.Differences) { Console.WriteLine($"  {difference}"); }
    return report.State switch { BlockState.On => 0, BlockState.Off => 3, _ => 4 };
}
