using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace OnionHop.Core.Engines;

/// <summary>How a program is started. There is no place for anything secret but the input: the rest is visible to every user of the computer.</summary>
internal sealed record ProgramStart(string File, ImmutableArray<string> Arguments, string WorkFolder)
{
    public IReadOnlyDictionary<string, string?> Environment { get; init; } = ImmutableDictionary<string, string?>.Empty;

    public string Input { get; init; } = "";

    /// <summary>Keeps the input open for as long as OnionHop lives, for a program that ends when it closes.</summary>
    public bool EndsWithInput { get; init; }
}

/// <summary>One running engine program with everything that it starts. Its output is read all the time, or it would stand still.</summary>
internal sealed class EngineProcess : IAsyncDisposable
{
    /// <summary>A program that was started by this one can hold the output open for longer.</summary>
    private static readonly TimeSpan TimeForLastLines = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan TimeAfterKill = TimeSpan.FromSeconds(3);

    private readonly Process _process;
    private readonly IDisposable? _tie;
    private readonly TimeProvider _time;
    private readonly Task _talking;

    private EngineProcess(Process process, IDisposable? tie, ProgramStart start, Action<string> onLine, TimeProvider time)
    {
        (_process, _tie, _time) = (process, tie, time);
        _talking = Task.WhenAll(WriteAsync(process.StandardInput, start), ReadAsync(process.StandardOutput, onLine), ReadAsync(process.StandardError, onLine));
        Exited = WaitForEndAsync();
    }

    /// <summary>The exit code, after the last line has been read. Never fails.</summary>
    public Task<int> Exited { get; }

    /// <param name="start">What to start.</param>
    /// <param name="tieToUs">Makes the system end the program together with OnionHop. Null where it cannot do that.</param>
    /// <param name="onLine">Gets every line of both outputs, also two at the same time.</param>
    /// <param name="time">For the time limits.</param>
    /// <exception cref="Win32Exception">The system did not start it.</exception>
    public static EngineProcess Start(ProgramStart start, Func<Process, IDisposable>? tieToUs, Action<string> onLine, TimeProvider time)
    {
        // Without the mark at the beginning, which Tor would take for the name of an option.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var info = new ProcessStartInfo(start.File, start.Arguments)
        {
            WorkingDirectory = start.WorkFolder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // On a Chinese Windows the console speaks something else (#91).
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        foreach (var (name, value) in start.Environment) info.Environment[name] = value;

        var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            throw;
        }

        return new EngineProcess(process, tieToUs?.Invoke(process), start, onLine, time);
    }

    /// <summary>Waits for the end, but not longer than this.</summary>
    public Task WaitAsync(TimeSpan limit) => Task.WhenAny(Exited, Task.Delay(limit, _time));

    /// <summary>For a program that was started with <see cref="ProgramStart.EndsWithInput"/>: asks it to end.</summary>
    public void CloseInput()
    {
        try
        {
            _process.StandardInput.Close();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            // It is gone, or it was killed before it had read all.
        }
    }

    /// <summary>If the program still runs, it and all its children are killed.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!Exited.IsCompleted) await KillAsync().ConfigureAwait(false);
        CloseInput();
        _tie?.Dispose();
        _process.Dispose();
    }

    /// <summary>What the system meant when it did not start a program (#74).</summary>
    public static string WhyNotStarted(Win32Exception error) => (OperatingSystem.IsWindows(), error.NativeErrorCode) switch
    {
        (_, 2 or 3) => "The file is gone",
        (true, 5) or (false, 1 or 13) => "There is no right to run it",
        (true, 193 or 216) or (false, 8 or 86) => "It is made for another kind of computer",
        (true, 225 or 226) => "A virus scanner blocks it",
        (true, 1260 or 4551) => "A rule of this computer blocks it",
        var (_, code) => $"The system gives error {code}",
    };

    private async Task KillAsync()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It has just ended, or a child of it has.
        }

        // Longer it only takes when the system itself is stuck. Then waiting does not help either.
        await WaitAsync(TimeAfterKill).ConfigureAwait(false);
    }

    private async Task<int> WaitForEndAsync()
    {
        await _process.WaitForExitAsync().ConfigureAwait(false);
        var code = _process.ExitCode;
        await Task.WhenAny(_talking, Task.Delay(TimeForLastLines, _time)).ConfigureAwait(false);
        return code;
    }

    private static async Task WriteAsync(StreamWriter input, ProgramStart start)
    {
        try
        {
            await input.WriteAsync(start.Input).ConfigureAwait(false);
            await input.FlushAsync().ConfigureAwait(false);
            if (!start.EndsWithInput) input.Close();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // It has ended before it read all. Its last words say why.
        }
    }

    private static async Task ReadAsync(StreamReader output, Action<string> onLine)
    {
        try
        {
            while (await output.ReadLineAsync().ConfigureAwait(false) is { } line) onLine(line);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // The program is gone.
        }
    }
}
