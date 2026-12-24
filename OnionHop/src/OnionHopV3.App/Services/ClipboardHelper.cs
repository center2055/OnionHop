using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using OnionHopV3.Core.Services;

namespace OnionHopV3.App.Services;

public static class ClipboardHelper
{
    public static async Task SetTextAsync(Control control, string text)
        => await SetTextAsync(control, text, clearAfterDelay: false);

    public static async Task SetTextAsync(Control control, string text, bool clearAfterDelay)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            try
            {
                var isRoot = string.Equals(Environment.UserName, "root", StringComparison.OrdinalIgnoreCase);
                string? consoleUser = null;

                if (isRoot)
                {
                    var userProbe = new ProcessStartInfo("/usr/bin/stat", "-f %Su /dev/console")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };

                    var userProcess = Process.Start(userProbe);
                    if (userProcess != null)
                    {
                        consoleUser = (await userProcess.StandardOutput.ReadToEndAsync()).Trim();
                        await userProcess.WaitForExitAsync();
                    }
                }

                ProcessStartInfo clipboardProcess;
                if (isRoot && !string.IsNullOrWhiteSpace(consoleUser) && consoleUser != "root")
                {
                    clipboardProcess = new ProcessStartInfo("/usr/bin/su", $"{consoleUser} -c /usr/bin/pbcopy")
                    {
                        RedirectStandardInput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                }
                else
                {
                    clipboardProcess = new ProcessStartInfo("/usr/bin/pbcopy")
                    {
                        RedirectStandardInput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                }

                var process = Process.Start(clipboardProcess);
                if (process != null)
                {
                    await process.StandardInput.WriteAsync(text);
                    process.StandardInput.Close();
                    await process.WaitForExitAsync();
                }

                if (clearAfterDelay)
                {
                    _ = ClearMacClipboardIfUnchangedAsync(text);
                }

                return;
            }
            catch
            {
                return;
            }
        }

        if (OperatingSystem.IsLinux())
        {
            foreach (var tool in LinuxCopyTools(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            {
                if (await TryCopyWithAsync(tool, text))
                {
                    if (clearAfterDelay)
                    {
                        _ = ClearLinuxClipboardIfUnchangedAsync(text);
                    }

                    return;
                }
            }

            // Many systems have neither tool. The window's own clipboard below works too, only its text is gone
            // once OnionHop exits, unless the desktop has a clipboard manager.
        }

        try
        {
            var topLevel = TopLevel.GetTopLevel(control);
            if (topLevel?.Clipboard != null)
            {
                await topLevel.Clipboard.SetTextAsync(text);
                if (clearAfterDelay)
                {
                    _ = ClearAvaloniaClipboardIfUnchangedAsync(topLevel, text);
                }
            }
        }
        catch (Exception ex)
        {
            StartupLogger.Write("Copying to the clipboard failed.", ex);
        }
    }

    /// <summary>wl-copy only works in a Wayland session. xclip works in both, through XWayland in that one.</summary>
    internal static string[] LinuxCopyTools(string? waylandDisplay) =>
        string.IsNullOrWhiteSpace(waylandDisplay) ? ["xclip"] : ["wl-copy", "xclip"];

    /// <summary>False when the tool is not installed, reports an error or does not answer.</summary>
    internal static async Task<bool> TryCopyWithAsync(string tool, string text)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, tool == "xclip" ? "-selection clipboard" : string.Empty)
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (process == null)
            {
                return false;
            }

            // Both tools hand the text to a background process of theirs and exit at once.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.StandardInput.WriteAsync(text.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task ClearAvaloniaClipboardIfUnchangedAsync(TopLevel topLevel, string originalText)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (topLevel.Clipboard == null)
            {
                return;
            }

            var current = await topLevel.Clipboard.TryGetTextAsync();
            if (string.Equals(current, originalText, StringComparison.Ordinal))
            {
                await topLevel.Clipboard.SetTextAsync(string.Empty);
            }
        }
        catch
        {
        }
    }

    private static async Task ClearMacClipboardIfUnchangedAsync(string originalText)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            var process = Process.Start(new ProcessStartInfo("/usr/bin/pbpaste")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (process == null)
            {
                return;
            }

            var current = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (string.Equals(current, originalText, StringComparison.Ordinal))
            {
                var clearProcess = Process.Start(new ProcessStartInfo("/usr/bin/pbcopy")
                {
                    RedirectStandardInput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (clearProcess != null)
                {
                    clearProcess.StandardInput.Close();
                    await clearProcess.WaitForExitAsync();
                }
            }
        }
        catch
        {
        }
    }

    private static async Task ClearLinuxClipboardIfUnchangedAsync(string originalText)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            var isWayland = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
            var readTool = isWayland && File.Exists("/usr/bin/wl-paste") ? "wl-paste" : "xclip";
            var readArgs = readTool == "xclip" ? "-selection clipboard -o" : string.Empty;
            var readProcess = Process.Start(new ProcessStartInfo(readTool, readArgs)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (readProcess == null)
            {
                return;
            }

            var current = await readProcess.StandardOutput.ReadToEndAsync();
            await readProcess.WaitForExitAsync();
            if (!string.Equals(current, originalText, StringComparison.Ordinal))
            {
                return;
            }

            var writeTool = isWayland && File.Exists("/usr/bin/wl-copy") ? "wl-copy" : "xclip";
            var writeArgs = writeTool == "xclip" ? "-selection clipboard" : string.Empty;
            var writeProcess = Process.Start(new ProcessStartInfo(writeTool, writeArgs)
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (writeProcess != null)
            {
                writeProcess.StandardInput.Close();
                await writeProcess.WaitForExitAsync();
            }
        }
        catch
        {
        }
    }
}
