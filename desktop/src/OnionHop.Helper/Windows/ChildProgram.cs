using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace OnionHop.Helper.Windows;

/// <summary>A program that the helper has started. Nothing that it says gets into a file.</summary>
[SupportedOSPlatform("windows")]
internal sealed class ChildProgram : ICoreProcess
{
    private readonly Process _process;

    /// <exception cref="IOException">It cannot be started.</exception>
    public ChildProgram(string program, IReadOnlyList<string> arguments, string folder, Action<string> line)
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

        // The user can set variables that change what a program does, and this one runs as administrator.
        start.Environment.Clear();
        start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        start.Environment["TEMP"] = start.Environment["TMP"] = folder;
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
