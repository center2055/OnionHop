using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace OnionHop.Helper;

/// <summary>A program that the helper has started. Nothing that it says gets into a file.</summary>
internal sealed class ChildProgram : ICoreProcess
{
    private readonly Process _process;

    /// <param name="program">Its full path.</param>
    /// <param name="arguments">Each as one text.</param>
    /// <param name="folder">Where it works.</param>
    /// <param name="line">Gets every line that it says, on another thread.</param>
    /// <param name="variables">
    /// All that it gets. The user can set some that change what a program does, and this one has all rights. Null: the few
    /// without which no program of Windows works.
    /// </param>
    /// <exception cref="IOException">It cannot be started.</exception>
    public ChildProgram(string program, IReadOnlyList<string> arguments, string folder, Action<string> line, IReadOnlyDictionary<string, string>? variables = null)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        start.Environment.Clear();
        foreach (var (name, value) in variables ?? OfWindows(folder)) start.Environment[name] = value;
        _process = new Process { StartInfo = start };
        try
        {
            _process.Start();
        }
        catch (Win32Exception error)
        {
            _process.Dispose();
            throw new IOException($"{Path.GetFileName(program)} cannot be started: {error.Message}", error);
        }

        _process.StandardInput.Close();
        Ended = EndAsync(line);
    }

    public Task<int> Ended { get; }

    public void Kill()
    {
        try
        {
            _process.Kill();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // It is ending right now.
        }
    }

    public void Dispose() => _process.Dispose();

    private static Dictionary<string, string> OfWindows(string folder) =>
        new() { ["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows), ["TEMP"] = folder, ["TMP"] = folder };

    private async Task<int> EndAsync(Action<string> line)
    {
        await Task.WhenAll(ReadAsync(_process.StandardOutput, line), ReadAsync(_process.StandardError, line)).ConfigureAwait(false);
        await _process.WaitForExitAsync().ConfigureAwait(false);
        return _process.ExitCode;
    }

    private static async Task ReadAsync(StreamReader from, Action<string> line)
    {
        try
        {
            while (await from.ReadLineAsync().ConfigureAwait(false) is { } text) line(text);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // Its end is what counts.
        }
    }
}
