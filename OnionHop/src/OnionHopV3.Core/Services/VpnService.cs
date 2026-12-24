using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core;
using OnionHopV3.Core.Networking;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Platform.MacOS;
using OnionHopV3.Core.Platform.Windows;

namespace OnionHopV3.Core.Services;

internal sealed class VpnService : IDisposable
{
    private const string TunInterfaceName = "OnionHop";
    private const string RouteHalfDefaultA = "0.0.0.0";
    private const string RouteHalfDefaultB = "128.0.0.0";
    private const string XrayPreferredTunAddress = "172.19.0.1";
    private const string XrayPreferredTunMask = "255.255.255.252";
    private const int XrayRouteMetric = 1;
    private readonly Action<string> _log;
    private readonly object _processLock = new();
    private Process? _process;
    private bool _xrayRoutesApplied;
    private int? _lastExitCode;
    private bool _disposed;
    private string? _xrayTunInterface;
    // The Wintun/TUN adapter name for the current launch. On Windows this gets a unique suffix per
    // connect (see ResolveTunInterfaceName) so a leftover adapter from a still-tearing-down previous
    // session can never collide with the new one. Resolved in PrepareLaunchArtifactsAsync and reused
    // for config generation, route setup and route teardown within the same connection.
    private string _tunInterfaceName = TunInterfaceName;
    private CancellationTokenSource? _privilegedMonitorCts;
    private string? _privilegedSessionDir;
    private string? _privilegedRunnerScriptPath;
    private string? _privilegedLogPath;
    private string? _privilegedSupervisorPidPath;
    private string? _privilegedCorePidPath;
    private string? _privilegedExitCodePath;
    private string? _privilegedCoreMode;
    private string? _privilegedTunInterface;
    private bool _privilegedManagesOnionResolver;
    private string? _privilegedStopMarkerPath;
    private string? _privilegedStartedMarkerPath;
    private string? _privilegedConfigKey;
    private long _privilegedLogOffset;
    private Process? _privilegedLauncherProcess;

    public VpnService(Action<string> log)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public event DataReceivedEventHandler? OutputReceived;
    public event Action<string>? OutputLineReceived;
    public event EventHandler? Exited;

    public bool IsRunning
    {
        get
        {
            lock (_processLock)
            {
                if (_process != null)
                {
                    return !_process.HasExited;
                }
            }

            return IsPrivilegedTunnelRunning();
        }
    }

    public int? ExitCode { get { lock (_processLock) { return _lastExitCode ?? (_process?.HasExited == true ? _process.ExitCode : null); } } }

    /// <summary>
    /// Whether a Linux user without root can still bring the tunnel up: polkit's pkexec runs only the
    /// tunnel core as root, behind the desktop's password dialog (#90).
    /// </summary>
    public static bool CanElevateWithPkexec => OperatingSystem.IsLinux() && PlatformHelper.IsCommandAvailable("pkexec");

    /// <summary>
    /// Where the Linux root runner keeps its script, config copy and state files. Root runs and reads
    /// them, so they must not sit in the shared /tmp, where another user could swap them: the
    /// per-user runtime directory (/run/user/UID, mode 0700) or, without one, the user's cache.
    /// </summary>
    internal static string ResolveLinuxSessionDir(string? xdgRuntimeDir, string home) =>
        !string.IsNullOrWhiteSpace(xdgRuntimeDir) && Path.IsPathRooted(xdgRuntimeDir)
            ? Path.Combine(xdgRuntimeDir, "onionhop-tun")
            : Path.Combine(home, ".cache", "onionhop-tun");

    public async Task StartAsync(VpnLaunchConfig config, CancellationToken token)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(VpnService));
        }

        token.ThrowIfCancellationRequested();
        var launch = await PrepareLaunchArtifactsAsync(config, token).ConfigureAwait(false);

        // Without root, macOS asks through its authorization dialog and Linux through polkit
        // (pkexec), and only the tunnel core runs as root; the app stays in the user's session (#90).
        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && !PlatformHelper.IsAdministrator())
        {
            _lastExitCode = null;
            if (!CanReusePrivilegedTunnel(launch.ConfigKey))
            {
                Stop();
                await LaunchPrivilegedTunnelAsync(launch, config, token).ConfigureAwait(false);
            }

            await WaitForPrivilegedTunnelReadyAsync(launch.VpnCoreLabel, launch.StartupDelayMs, token).ConfigureAwait(false);
            return;
        }

        Stop();
        _lastExitCode = null;

        var psi = new ProcessStartInfo(launch.VpnCorePath, $"run -c \"{launch.ConfigPath}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = launch.WorkDir
        };
        psi.WithUtf8Output();

        // A leftover TUN adapter from a previous session makes sing-box fail at startup with
        // "configure tun interface: Cannot create a file when that file already exists." The cleanup
        // below clears it, but Wintun adapter teardown is asynchronous, so retry a couple of times -
        // re-running the cleanup and waiting longer each round - before giving up.
        const int maxTunStartAttempts = 3;
        // Some Windows machines refuse to put an IPv6 address on a freshly created tunnel adapter even
        // though IPv6 works on their normal adapters, and the core treats that as fatal at startup.
        // One retry with the address stripped gets the tunnel up (#81).
        var tunIpv6Removed = false;
        for (var attempt = 1; ; attempt++)
        {
            if (OperatingSystem.IsWindows())
            {
                KillStaleVpnCores();
            }

            // Capture startup output for crash diagnostics.
            var startupLines = new List<string>();
            void CaptureStartupOutput(object s, DataReceivedEventArgs args)
            {
                if (!string.IsNullOrWhiteSpace(args.Data))
                {
                    lock (startupLines)
                    {
                        startupLines.Add(args.Data);
                    }
                }
            }

            _process = new Process
            {
                StartInfo = psi,
                EnableRaisingEvents = true
            };

            _process.Exited += HandleExited;
            _process.OutputDataReceived += HandleOutput;
            _process.OutputDataReceived += CaptureStartupOutput;
            _process.ErrorDataReceived += HandleOutput;
            _process.ErrorDataReceived += CaptureStartupOutput;

            if (!_process.Start())
            {
                throw new InvalidOperationException($"Unable to launch {launch.VpnCoreLabel}.");
            }

            if (config.EndsWithOnionHop)
            {
                Platform.Windows.WindowsChildProcessJob.Track(_process);
            }

            config.ProcessStarted?.Invoke(_process);

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            await Task.Delay(launch.StartupDelayMs, token);

            // Detach startup capture.
            try
            {
                _process.OutputDataReceived -= CaptureStartupOutput;
                _process.ErrorDataReceived -= CaptureStartupOutput;
            }
            catch
            {
            }

            if (!_process.HasExited)
            {
                break; // started successfully
            }

            string crashDetail;
            lock (startupLines)
            {
                crashDetail = startupLines.Count > 0
                    ? string.Join("\n", startupLines)
                    : "(no output captured)";
            }

            var exitCode = _process.ExitCode;

            // The TUN adapter from a previous session was still present. Tear down the failed process,
            // clean the adapter harder, wait, and try again.
            var tunAdapterBusy = OperatingSystem.IsWindows()
                && crashDetail.Contains("already exist", StringComparison.OrdinalIgnoreCase);
            if (tunAdapterBusy && attempt < maxTunStartAttempts)
            {
                _log($"{launch.VpnCoreLabel} couldn't create the TUN adapter (it was still present); cleaning up and retrying ({attempt}/{maxTunStartAttempts - 1}).");
                try
                {
                    _process.OutputDataReceived -= HandleOutput;
                    _process.ErrorDataReceived -= HandleOutput;
                    _process.Exited -= HandleExited;
                    _process.Dispose();
                }
                catch
                {
                }

                _process = null;
                RemoveStaleWindowsTunAdapter();
                try { await Task.Delay(1500, token).ConfigureAwait(false); } catch { }
                continue;
            }

            // Windows would not attach the IPv6 address to the tunnel adapter. That is fatal to the
            // core but not to us: strip the address and bring the tunnel up IPv4-only. Nothing is lost,
            // because the IPv6 half is exactly what failed to come up (#81).
            if (!tunIpv6Removed
                && crashDetail.Contains("set ipv6 address", StringComparison.OrdinalIgnoreCase))
            {
                // Point at the usual Windows culprit first, so the user learns the real fix even
                // though the IPv4-only retry below gets them connected either way (#81).
                var ipv6Hint = WindowsIpv6Diagnostics.DescribeSuspectIpv6Configuration();
                if (ipv6Hint != null)
                {
                    _log(ipv6Hint);
                }

                if (!TryRemoveTunIpv6Address(launch.ConfigPath))
                {
                    // Nothing to strip, so a retry would fail identically: report the real failure.
                    _log($"{launch.VpnCoreLabel} crash output:\n{crashDetail}");
                    throw new InvalidOperationException(
                        $"{launch.VpnCoreLabel} exited unexpectedly during startup (exit code {exitCode}).\n{crashDetail}");
                }

                tunIpv6Removed = true;
                _log($"{launch.VpnCoreLabel} could not be given an IPv6 address on this system; retrying with an IPv4-only tunnel.");
                try
                {
                    _process.OutputDataReceived -= HandleOutput;
                    _process.ErrorDataReceived -= HandleOutput;
                    _process.Exited -= HandleExited;
                    _process.Dispose();
                }
                catch
                {
                }

                _process = null;
                continue;
            }

            _log($"{launch.VpnCoreLabel} crash output:\n{crashDetail}");
            throw new InvalidOperationException(
                $"{launch.VpnCoreLabel} exited unexpectedly during startup (exit code {exitCode}).\n{crashDetail}");
        }

        // Xray creates the TUN interface but does NOT set up system routes (unlike sing-box auto_route).
        // We must add routes manually so traffic actually flows through the tunnel.
        if (string.Equals(launch.VpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal))
        {
            if (OperatingSystem.IsWindows())
            {
                await EnsureXrayTunRoutesAsync(token).ConfigureAwait(false);
            }
            else
            {
                SetupXrayRoutes(_tunInterfaceName);
            }
        }

        // Tor-only mode blocks every outbound connection but Tor's (#94). In TUN mode apps reach Tor
        // through this adapter, which gets a new name on every connect, so allow it now.
        if (OperatingSystem.IsWindows())
        {
            TorOnlyFirewall.AllowTunAdapterIfOn(_tunInterfaceName, _log);
        }
    }

    public async Task PrepareMacPrivilegedTunnelAsync(VpnLaunchConfig config, CancellationToken token)
    {
        if (!OperatingSystem.IsMacOS() || PlatformHelper.IsAdministrator())
        {
            return;
        }

        token.ThrowIfCancellationRequested();
        var launch = await PrepareLaunchArtifactsAsync(config, token).ConfigureAwait(false);
        if (CanReusePrivilegedTunnel(launch.ConfigKey))
        {
            _log("Reusing prepared macOS administrator tunnel session.");
            return;
        }

        Stop();
        _lastExitCode = null;
        await LaunchPrivilegedTunnelAsync(launch, config, token).ConfigureAwait(false);
    }

    /// <summary>Ends a core that ran on after the helper that had started it crashed.</summary>
    public void StopLeftoverCore()
    {
        if (_process == null)
        {
            KillStaleVpnCores();
        }
    }

    /// <summary>
    /// Ends the cores in <paramref name="folder"/>, OnionHop's own, that ran on after the OnionHop that had
    /// started them crashed. Those of other programs are left alone. Needs administrator rights.
    /// </summary>
    public void StopLeftoverCoreOf(string folder)
    {
        if (_process != null)
        {
            return;
        }

        foreach (var process in new[] { "sing-box", "xray" }.SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                try
                {
                    if (IsInFolder(process.MainModule?.FileName, folder))
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(3000);
                        _log("Ended a tunnel that was left running by an earlier session.");
                    }
                }
                catch
                {
                    // It has just ended, or it is not ours to look at.
                }
            }
        }
    }

    internal static bool IsInFolder(string? file, string folder) =>
        file != null && Path.GetFullPath(file).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public void Stop()
    {
        var stoppedPrivilegedTunnel = StopPrivilegedTunnelIfNeeded();
        RemoveXrayRoutes();

        Process? proc;
        lock (_processLock)
        {
            proc = _process;
            _process = null;
        }

        if (proc == null)
        {
            if (!stoppedPrivilegedTunnel)
            {
                return;
            }

            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    proc.CloseMainWindow();
                    proc.WaitForExit(1500);
                }
                catch
                {
                }

                proc.Kill(true);
                proc.WaitForExit(5000);
            }

            _lastExitCode = proc.HasExited ? proc.ExitCode : null;
        }
        catch (Exception ex)
        {
            _log($"Failed to stop VPN core: {ex.Message}");
        }
        finally
        {
            proc.OutputDataReceived -= HandleOutput;
            proc.ErrorDataReceived -= HandleOutput;
            proc.Exited -= HandleExited;
            proc.Dispose();
        }

        // sing-box was hard-killed (a console core ignores CloseMainWindow), so it did NOT remove its
        // own "OnionHop" Wintun adapter. Remove it now, at disconnect, so the OS has the full
        // disconnect->reconnect gap to release it - otherwise a quick reconnect races the still-tearing-
        // down adapter and sing-box fails with "configure tun interface: Cannot create a file when that
        // file already exists." (Start-time cleanup still runs too, as a backstop.)
        if (OperatingSystem.IsWindows())
        {
            RemoveStaleWindowsTunAdapter();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private void HandleExited(object? sender, EventArgs e)
    {
        Exited?.Invoke(sender, e);
    }

    /// <summary>
    /// Kill any orphaned sing-box/xray processes before starting a new one. A core that didn't exit
    /// cleanly (crash, killed app, leftover from a previous session) keeps the "OnionHop" Wintun
    /// adapter open, so the next TUN start fails with "Cannot create a file when that file already
    /// exists." Killing the holder releases the adapter. Stop() already cleared our tracked process,
    /// so anything still running here is orphaned.
    /// </summary>
    private void KillStaleVpnCores()
    {
        var killedAny = false;
        foreach (var name in new[] { "sing-box", "xray" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            foreach (var process in processes)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(3000);
                    killedAny = true;
                    _log($"Released TUN adapter: stopped orphaned {name} process (pid {process.Id}).");
                }
                catch
                {
                }
                finally
                {
                    try { process.Dispose(); } catch { }
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            // Killing the holder isn't always enough: a hard-killed core can leave the "OnionHop"
            // Wintun adapter behind with no owning process, and then there is nothing for the loop
            // above to find - yet the next TUN start still fails with "Cannot create a file when that
            // file already exists." Explicitly remove the leftover adapter (best effort) and always
            // give Wintun a moment to settle, even when no orphaned core was found.
            RemoveStaleWindowsTunAdapter();
            try { Thread.Sleep(killedAny ? 800 : 400); } catch { }
        }
        else if (killedAny)
        {
            // Give the tun device a moment to tear down before we recreate it.
            try { Thread.Sleep(500); } catch { }
        }
    }

    /// <summary>
    /// Removes any leftover "OnionHop" Wintun adapter from a previous session (Windows only). A core
    /// that was hard-killed can leave the adapter registered with no owning process, which makes the
    /// next sing-box TUN start fail with "Cannot create a file when that file already exists." This
    /// runs elevated in TUN mode, so Remove-NetAdapter is available. Best effort - never throws.
    /// </summary>
    private void RemoveStaleWindowsTunAdapter()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            // Match every adapter whose name or alias starts with "OnionHop", including hidden ones -
            // so we catch leftovers regardless of the per-connect unique suffix (see
            // ResolveTunInterfaceName), and even if the adapter is hidden or its friendly name drifted.
            // Prefix-scoped to "OnionHop" so other apps' Wintun adapters (e.g. WireGuard) are never
            // touched. Remove-NetAdapter is asynchronous: it returns before Wintun finishes tearing the
            // adapter down. If a core starts during that window it still sees the adapter and fails with
            // "Cannot create a file when that file already exists" (and its internal retry pushes the
            // FATAL ~15s out, past our startup check, so the helper wrongly reports success). The unique
            // per-connect name already makes that collision impossible, but we still poll until every
            // matching adapter is actually gone (up to ~5s) so stale ones never pile up.
            var script =
                $"$ErrorActionPreference='SilentlyContinue';" +
                $"function Get-OnionAdapter {{ Get-NetAdapter -IncludeHidden | Where-Object {{ $_.Name -like '{TunInterfaceName}*' -or $_.InterfaceAlias -like '{TunInterfaceName}*' }} }};" +
                $"$a=Get-OnionAdapter;" +
                $"if($a){{ $a|Remove-NetAdapter -Confirm:$false; for($i=0;$i -lt 20;$i++){{ Start-Sleep -Milliseconds 250; if(-not (Get-OnionAdapter)){{ break }} }} }}";
            var psi = new ProcessStartInfo("powershell")
            {
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var cleanup = Process.Start(psi);
            if (cleanup == null)
            {
                return;
            }

            if (!cleanup.WaitForExit(9000))
            {
                try { cleanup.Kill(true); } catch { }
                return;
            }

            _log($"Cleared any leftover {TunInterfaceName} TUN adapter before starting.");
        }
        catch (Exception ex)
        {
            _log($"TUN adapter cleanup skipped: {ex.Message}");
        }
    }

    private void HandleOutput(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.Data))
        {
            OutputLineReceived?.Invoke(e.Data);
        }

        OutputReceived?.Invoke(sender, e);
    }

    private void SetupXrayRoutes(string interfaceName)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                PlatformHelper.RunCommandSuccess("route", $"add -net 0.0.0.0/1 -interface {interfaceName}");
                PlatformHelper.RunCommandSuccess("route", $"add -net 128.0.0.0/1 -interface {interfaceName}");
            }
            else if (OperatingSystem.IsLinux())
            {
                PlatformHelper.RunCommandSuccess("ip", $"route add 0.0.0.0/1 dev {interfaceName}");
                PlatformHelper.RunCommandSuccess("ip", $"route add 128.0.0.0/1 dev {interfaceName}");
            }

            _xrayTunInterface = interfaceName;
            _log($"Added system routes via {interfaceName}");
        }
        catch (Exception ex)
        {
            _log($"Warning: failed to add system routes for xray TUN: {ex.Message}");
        }
    }

    private void RemoveXrayRoutes()
    {
        if (OperatingSystem.IsWindows())
        {
            if (_xrayRoutesApplied)
            {
                RemoveXrayTunRoutes();
            }

            return;
        }

        var iface = _xrayTunInterface;
        if (iface == null)
        {
            return;
        }

        _xrayTunInterface = null;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                PlatformHelper.RunCommandSuccess("route", $"delete -net 0.0.0.0/1 -interface {iface}");
                PlatformHelper.RunCommandSuccess("route", $"delete -net 128.0.0.0/1 -interface {iface}");
            }
            else if (OperatingSystem.IsLinux())
            {
                PlatformHelper.RunCommandSuccess("ip", $"route del 0.0.0.0/1 dev {iface}");
                PlatformHelper.RunCommandSuccess("ip", $"route del 128.0.0.0/1 dev {iface}");
            }

            _log($"Removed system routes for {iface}");
        }
        catch
        {
            // Best effort — interface may already be gone.
        }
    }

    private async Task<VpnLaunchArtifacts> PrepareLaunchArtifactsAsync(VpnLaunchConfig config, CancellationToken token)
    {
        var vpnCoreMode = NormalizeTunCoreMode(config.VpnCoreMode);
        _tunInterfaceName = ResolveTunInterfaceName();
        var vpnCorePath = string.Equals(vpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal)
            ? config.XrayPath
            : config.SingBoxPath;
        var vpnCoreLabel = string.Equals(vpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal)
            ? "xray"
            : "sing-box";

        if (!File.Exists(vpnCorePath))
        {
            throw new FileNotFoundException($"VPN component missing: vpn/{Path.GetFileName(vpnCorePath)}", vpnCorePath);
        }

        // The (elevated) Windows helper executes this path, so a caller that can drive the IPC must
        // not be able to make it run an arbitrary binary. Confirm it resolves inside the app's own
        // install/runtime directory before launching.
        EnsureTrustedCoreBinary(vpnCorePath);

        if (PlatformHelper.NeedsWintun && (string.IsNullOrWhiteSpace(config.WintunPath) || !File.Exists(config.WintunPath)))
        {
            throw new FileNotFoundException("VPN component missing: vpn/wintun.dll", config.WintunPath);
        }

        if (PlatformHelper.NeedsWintun)
        {
            EnsureTrustedCoreBinary(config.WintunPath!);
        }

        var workDir = Path.GetDirectoryName(vpnCorePath) ?? AppContext.BaseDirectory;
        var configDir = Path.Combine(Path.GetTempPath(), "OnionHop", vpnCoreLabel);
        Directory.CreateDirectory(configDir);
        var configPath = Path.Combine(configDir, $"{vpnCoreLabel}.json");

        string configJson;
        if (string.Equals(vpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal))
        {
            configJson = XrayConfigBuilder.BuildJson(
                config.HybridRouting,
                config.SecureDns,
                config.SocksPort,
                config.TorAppProcessNames,
                config.BypassAppProcessNames,
                config.RouteAllWebTrafficThroughTor,
                config.BlockQuicForTorApps,
                config.BlockUdpTraffic,
                config.DohServer,
                config.DohServerPort,
                config.DohPath,
                config.TunMtu,
                ResolvePrimaryIpv4Address(),
                _tunInterfaceName);
        }
        else
        {
            // Verify the remote geo rule-sets exist before referencing them: sing-box treats a
            // rule-set 404 as FATAL and the whole start fails (issue #68). Misses are aliased
            // ("ir" -> "category-ir") or dropped with a warning in the log.
            var bypassCountryCodes = await GeoRuleSetResolver.FilterCountryCodesAsync(config.BypassCountryCodes, _log, token).ConfigureAwait(false);
            var blockCountryCodes = await GeoRuleSetResolver.FilterCountryCodesAsync(config.BlockCountryCodes, _log, token).ConfigureAwait(false);
            var bypassSiteCategories = await GeoRuleSetResolver.ResolveGeositeCategoriesAsync(config.BypassSiteCategories, _log, token).ConfigureAwait(false);
            var blockSiteCategories = await GeoRuleSetResolver.ResolveGeositeCategoriesAsync(config.BlockSiteCategories, _log, token).ConfigureAwait(false);

            configJson = VpnConfigBuilder.BuildJson(
                config.HybridRouting,
                config.SecureDns,
                config.SocksPort,
                config.TorAppProcessNames,
                config.BypassAppProcessNames,
                config.RouteAllWebTrafficThroughTor,
                config.BlockQuicForTorApps,
                config.BlockUdpTraffic,
                config.DohServer,
                config.DohServerPort,
                config.DohPath,
                config.TunStack,
                config.TunMtu,
                config.TunStrictRoute,
                !config.TunDisableIpv6 && HasUsableIpv6(_log),
                _tunInterfaceName,
                config.BypassRoutingEntries,
                config.BlockRoutingEntries,
                bypassCountryCodes,
                blockCountryCodes,
                bypassSiteCategories,
                blockSiteCategories,
                // Rule-sets cached on disk (fetched through Tor in the background, issue #68) are
                // referenced locally so the start does not depend on GitHub being reachable.
                GeoRuleSetCache.TryGetLocalPath,
                // Resolves the domains routed around Tor (#92). Read now, from the real adapter.
                LanAddressFinder.GetNetworkDnsServerIPv4());
        }
        await File.WriteAllTextAsync(configPath, configJson, token).ConfigureAwait(false);

        _log($"Starting {vpnCoreLabel} with config: {configPath}");
        _log($"{vpnCoreLabel} config:\n{configJson}");

        var startupDelayMs = string.Equals(vpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal)
            ? 2000
            : 750;
        var configKey = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    $"{vpnCoreMode}\n{config.ManageOnionResolver}\n{config.OnionDnsNameServer ?? string.Empty}\n{configJson}")));

        return new VpnLaunchArtifacts(
            VpnCoreMode: vpnCoreMode,
            VpnCorePath: vpnCorePath,
            VpnCoreLabel: vpnCoreLabel,
            WorkDir: workDir,
            ConfigPath: configPath,
            StartupDelayMs: startupDelayMs,
            ConfigKey: configKey);
    }

    private async Task LaunchPrivilegedTunnelAsync(VpnLaunchArtifacts launch, VpnLaunchConfig config, CancellationToken token)
    {
        var linux = OperatingSystem.IsLinux();
        if (linux && !CanElevateWithPkexec)
        {
            throw new InvalidOperationException(
                "TUN/VPN mode needs root on Linux, and polkit's pkexec, which OnionHop uses to ask for it, is not installed.");
        }

        string sessionDir;
        if (linux)
        {
            sessionDir = ResolveLinuxSessionDir(
                Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(sessionDir, ownerOnly);
            File.SetUnixFileMode(sessionDir, ownerOnly);
        }
        else
        {
            sessionDir = Path.Combine(Path.GetTempPath(), "OnionHop", "mac-vpn");
            Directory.CreateDirectory(sessionDir);
        }

        var logPath = Path.Combine(sessionDir, $"{launch.VpnCoreLabel}.log");
        var supervisorPidPath = Path.Combine(sessionDir, "supervisor.pid");
        var corePidPath = Path.Combine(sessionDir, "core.pid");
        var exitCodePath = Path.Combine(sessionDir, "exit.code");
        var stopMarkerPath = Path.Combine(sessionDir, "stop.marker");
        var startedMarkerPath = Path.Combine(sessionDir, "started.marker");
        var runnerScriptPath = Path.Combine(sessionDir, $"{launch.VpnCoreLabel}-runner.sh");
        var tunInterface = string.Equals(launch.VpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal)
            ? _tunInterfaceName
            : string.Empty;

        // Clean up old state files.
        foreach (var f in new[] { logPath, supervisorPidPath, corePidPath, exitCodePath, stopMarkerPath, startedMarkerPath })
        {
            try { File.Delete(f); } catch { }
        }

        File.WriteAllText(logPath, string.Empty);

        // Root reads the config too: on Linux it lives in the shared /tmp, so give root a copy in the
        // private session directory instead.
        var configPath = launch.ConfigPath;
        if (linux)
        {
            configPath = Path.Combine(sessionDir, Path.GetFileName(launch.ConfigPath));
            File.Copy(launch.ConfigPath, configPath, overwrite: true);
        }

        // Build the combined runner script (setup, VPN start, monitor). It runs synchronously as
        // root, keeping its launcher (osascript, or the process pkexec turns into) alive for the
        // lifetime of the VPN session.
        File.WriteAllText(
            runnerScriptPath,
            BuildPrivilegedRunnerScript(
                sessionDir,
                launch.WorkDir,
                launch.VpnCorePath,
                configPath,
                logPath,
                supervisorPidPath,
                corePidPath,
                exitCodePath,
                stopMarkerPath,
                startedMarkerPath,
                config.SocksPort,
                tunInterface,
                launch.StartupDelayMs,
                config.ManageOnionResolver,
                config.OnionDnsNameServer,
                linux,
                appPid: linux ? Environment.ProcessId : 0));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                runnerScriptPath,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        }

        token.ThrowIfCancellationRequested();

        ProcessStartInfo psi;
        if (linux)
        {
            // pkexec shows the desktop's polkit password dialog and then turns into the runner, as
            // root, with the same process id, so the launcher stays alive for the whole session too.
            psi = new ProcessStartInfo("pkexec")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(runnerScriptPath);
        }
        else
        {
            // Launch osascript as a non-blocking Process. The runner script runs directly
            // inside the admin context (no backgrounding with nohup), so the osascript process
            // stays alive for the entire VPN session. This avoids the issue where backgrounded
            // processes get killed when the Authorization Services context exits.
            var appleScript = $"do shell script \"/bin/sh \" & quoted form of \"{MacAuthorization.EscapeAppleScriptString(runnerScriptPath)}\" with administrator privileges";
            psi = new ProcessStartInfo("osascript")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(appleScript);
        }

        var launcherName = linux ? "pkexec" : "osascript";
        var launcherStderr = new List<string>();
        var launcherProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
        launcherProcess.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                lock (launcherStderr) { launcherStderr.Add(args.Data); }
            }
        };
        launcherProcess.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                _log($"[{launcherName}] {args.Data}");
            }
        };
        if (!launcherProcess.Start())
        {
            throw new InvalidOperationException(linux
                ? "Failed to launch pkexec to ask for root."
                : "Failed to launch macOS authorization prompt.");
        }

        // Read output asynchronously to prevent buffer deadlocks.
        launcherProcess.BeginOutputReadLine();
        launcherProcess.BeginErrorReadLine();

        // Wait for the "started" marker (confirms admin auth succeeded and script is running)
        // or for the launcher to exit (user canceled the password dialog).
        var authWait = Stopwatch.StartNew();
        while (authWait.ElapsedMilliseconds < 180_000)
        {
            token.ThrowIfCancellationRequested();

            if (File.Exists(startedMarkerPath))
            {
                break;
            }

            if (launcherProcess.HasExited)
            {
                var exitCode = launcherProcess.ExitCode;
                launcherProcess.Dispose();
                if (!linux)
                {
                    throw new OperationCanceledException("Administrator privileges were not granted.");
                }

                string detail;
                lock (launcherStderr)
                {
                    detail = string.Join(" ", launcherStderr).Trim();
                }

                throw new InvalidOperationException(DescribePkexecFailure(exitCode, detail));
            }

            await Task.Delay(200, token).ConfigureAwait(false);
        }

        if (!File.Exists(startedMarkerPath))
        {
            try { launcherProcess.Kill(entireProcessTree: true); } catch { }
            launcherProcess.Dispose();
            throw new OperationCanceledException("Timed out waiting for administrator authorization.");
        }

        _privilegedLauncherProcess = launcherProcess;
        _privilegedSessionDir = sessionDir;
        _privilegedRunnerScriptPath = runnerScriptPath;
        _privilegedLogPath = logPath;
        _privilegedSupervisorPidPath = supervisorPidPath;
        _privilegedCorePidPath = corePidPath;
        _privilegedExitCodePath = exitCodePath;
        _privilegedCoreMode = launch.VpnCoreMode;
        _privilegedTunInterface = tunInterface;
        _privilegedManagesOnionResolver = config.ManageOnionResolver;
        _privilegedStopMarkerPath = stopMarkerPath;
        _privilegedStartedMarkerPath = startedMarkerPath;
        _privilegedConfigKey = launch.ConfigKey;
        _privilegedLogOffset = 0;
        StartPrivilegedMonitor();
        await Task.Delay(100, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Why pkexec gave up before the runner started. It exits 126 when the password dialog was
    /// dismissed; other failures, such as no polkit agent running in this session, say why on stderr.
    /// </summary>
    internal static string DescribePkexecFailure(int exitCode, string? stderr)
    {
        if (exitCode == 126)
        {
            return "Root access for the tunnel was not granted (the password dialog was closed).";
        }

        var detail = string.IsNullOrWhiteSpace(stderr) ? "." : $": {stderr.Trim()}";
        return $"pkexec could not start the tunnel (exit code {exitCode}){detail}";
    }

    private async Task WaitForPrivilegedTunnelReadyAsync(string vpnCoreLabel, int startupDelayMs, CancellationToken token)
    {
        try
        {
            var startupWait = Stopwatch.StartNew();
            var maxStartupWaitMs = Math.Max(15_000, startupDelayMs + 10_000);

            while (startupWait.ElapsedMilliseconds < maxStartupWaitMs)
            {
                token.ThrowIfCancellationRequested();

                if (TryGetPrivilegedExitCode(out var exitCode))
                {
                    _lastExitCode = exitCode;
                    var crashDetail = ReadPrivilegedLogTail();
                    throw new InvalidOperationException(
                        $"{vpnCoreLabel} exited unexpectedly during startup (exit code {exitCode}).\n{crashDetail}");
                }

                if (IsPrivilegedTunnelRunning())
                {
                    return;
                }

                await Task.Delay(200, token).ConfigureAwait(false);
            }

            var timeoutDetail = ReadPrivilegedLogTail();
            throw new InvalidOperationException(
                $"Unable to launch {vpnCoreLabel} through the administrator prompt.\n{timeoutDetail}");
        }
        catch
        {
            StopPrivilegedTunnelIfNeeded();
            throw;
        }
    }

    private bool StopPrivilegedTunnelIfNeeded()
    {
        if (_privilegedRunnerScriptPath == null &&
            _privilegedLogPath == null &&
            _privilegedSupervisorPidPath == null &&
            _privilegedCorePidPath == null &&
            _privilegedExitCodePath == null &&
            _privilegedLauncherProcess == null)
        {
            return false;
        }

        StopPrivilegedMonitor();

        // Signal the runner script to stop gracefully.
        SignalPrivilegedStop();

        // Wait for the runner script to detect the stop marker and exit cleanly.
        var stopWait = Stopwatch.StartNew();
        while (stopWait.ElapsedMilliseconds < 5000)
        {
            if (TryGetPrivilegedExitCode(out _))
            {
                break;
            }

            var launcherDead = _privilegedLauncherProcess == null ||
                               _privilegedLauncherProcess.HasExited;
            if (launcherDead && !IsPrivilegedTunnelRunning())
            {
                break;
            }

            Thread.Sleep(200);
        }

        // If still running, kill the osascript process tree (which includes the runner and VPN core).
        // On Linux the launcher became the root runner, which this user cannot kill; the stop marker
        // above is what ends it there.
        KillPrivilegedLauncherProcess();

        // If the VPN core is somehow still alive (e.g., it detached), use admin privileges to kill it.
        if (IsPrivilegedTunnelRunning())
        {
            var stopScript = BuildPrivilegedStopScript(
                _privilegedSupervisorPidPath,
                _privilegedCorePidPath,
                _privilegedExitCodePath,
                _privilegedCoreMode,
                _privilegedManagesOnionResolver,
                _privilegedTunInterface,
                linux: OperatingSystem.IsLinux());
            var (stopped, failure) = OperatingSystem.IsLinux()
                ? RunWithPkexec(stopScript, _privilegedSessionDir)
                : RunWithMacAuthorization(stopScript);

            if (!stopped)
            {
                _log($"Failed to stop VPN core: {failure}");
            }
        }

        CleanupPrivilegedStateFiles();
        ClearPrivilegedState();
        return true;
    }

    private static (bool Success, string Failure) RunWithMacAuthorization(string script)
    {
        var result = MacAuthorization.RunScript(script, requireAdministrator: true, timeoutMs: 60_000);
        return (result.Success, result.FailureMessage);
    }

    /// <summary>
    /// Runs a script as root through pkexec, from the private session directory. Only for the rare
    /// case of a tunnel core that outlived its runner: it asks for the password again.
    /// </summary>
    private static (bool Success, string Failure) RunWithPkexec(string script, string? sessionDir)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(sessionDir) || !CanElevateWithPkexec)
        {
            return (false, "pkexec is not available.");
        }

        var scriptPath = Path.Combine(sessionDir, "stop.sh");
        try
        {
            File.WriteAllText(scriptPath, script);
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var psi = new ProcessStartInfo("pkexec")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(scriptPath);
            using var process = Process.Start(psi);
            if (process == null)
            {
                return (false, "pkexec did not start.");
            }

            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                return (false, "pkexec did not finish within a minute.");
            }

            return process.ExitCode == 0
                ? (true, string.Empty)
                : (false, DescribePkexecFailure(process.ExitCode, stderr.Result));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { }
        }
    }

    private void KillPrivilegedLauncherProcess()
    {
        var proc = _privilegedLauncherProcess;
        if (proc == null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch
        {
        }
        finally
        {
            try { proc.Dispose(); } catch { }
            _privilegedLauncherProcess = null;
        }
    }
    private bool CanReusePrivilegedTunnel(string configKey)
    {
        if (string.IsNullOrWhiteSpace(configKey) ||
            !string.Equals(_privilegedConfigKey, configKey, StringComparison.Ordinal))
        {
            return false;
        }

        if (TryGetPrivilegedExitCode(out _))
        {
            return false;
        }

        // Check that the osascript process is still alive (runner is still running).
        if (_privilegedLauncherProcess == null || _privilegedLauncherProcess.HasExited)
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(_privilegedRunnerScriptPath) &&
               !string.IsNullOrWhiteSpace(_privilegedSupervisorPidPath);
    }

    private void StartPrivilegedMonitor()
    {
        StopPrivilegedMonitor();

        var logPath = _privilegedLogPath;
        var exitCodePath = _privilegedExitCodePath;
        if (string.IsNullOrWhiteSpace(logPath) || string.IsNullOrWhiteSpace(exitCodePath))
        {
            return;
        }

        _privilegedMonitorCts = new CancellationTokenSource();
        var token = _privilegedMonitorCts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    DrainPrivilegedLogLines(logPath);

                    if (TryGetPrivilegedExitCode(out var exitCode))
                    {
                        _lastExitCode = exitCode;
                        Exited?.Invoke(this, EventArgs.Empty);
                        return;
                    }

                    // Also detect if the osascript process died unexpectedly.
                    if (_privilegedLauncherProcess is { HasExited: true } deadProc && !TryGetPrivilegedExitCode(out _))
                    {
                        _log($"The tunnel's root launcher exited unexpectedly (exit code {deadProc.ExitCode}).");
                        _lastExitCode = -1;
                        Exited?.Invoke(this, EventArgs.Empty);
                        return;
                    }

                    await Task.Delay(750, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _log($"Failed to monitor the privileged tunnel: {ex.Message}");
                    return;
                }
            }
        }, token);
    }

    private void StopPrivilegedMonitor()
    {
        try
        {
            _privilegedMonitorCts?.Cancel();
            _privilegedMonitorCts?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _privilegedMonitorCts = null;
        }
    }

    private void DrainPrivilegedLogLines(string logPath)
    {
        if (!File.Exists(logPath))
        {
            return;
        }

        using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length < _privilegedLogOffset)
        {
            _privilegedLogOffset = 0;
        }

        stream.Seek(_privilegedLogOffset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        _privilegedLogOffset = stream.Position;

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            OutputLineReceived?.Invoke(line);
        }
    }

    private bool IsPrivilegedTunnelRunning()
    {
        var corePidPath = _privilegedCorePidPath;
        if (string.IsNullOrWhiteSpace(corePidPath) || !File.Exists(corePidPath))
        {
            return false;
        }

        if (TryGetPrivilegedExitCode(out _))
        {
            return false;
        }

        if (!TryReadIntFromFile(corePidPath, out var pid) || pid <= 0)
        {
            return false;
        }

        var psOutput = PlatformHelper.RunCommand("ps", $"-p {pid} -o pid=");
        return !string.IsNullOrWhiteSpace(psOutput);
    }

    private bool HasPrivilegedSupervisorProcess()
    {
        // Check the osascript process first (it hosts the runner script).
        if (_privilegedLauncherProcess is { HasExited: false })
        {
            return true;
        }

        var supervisorPidPath = _privilegedSupervisorPidPath;
        if (string.IsNullOrWhiteSpace(supervisorPidPath) || !File.Exists(supervisorPidPath))
        {
            return false;
        }

        if (!TryReadIntFromFile(supervisorPidPath, out var pid) || pid <= 0)
        {
            return false;
        }

        var psOutput = PlatformHelper.RunCommand("ps", $"-p {pid} -o pid=");
        return !string.IsNullOrWhiteSpace(psOutput);
    }

    private bool TryGetPrivilegedExitCode(out int exitCode)
    {
        var exitCodePath = _privilegedExitCodePath;
        if (string.IsNullOrWhiteSpace(exitCodePath) || !File.Exists(exitCodePath))
        {
            exitCode = default;
            return false;
        }

        return TryReadIntFromFile(exitCodePath, out exitCode);
    }

    /// <summary>
    /// Strips every IPv6 address from the tunnel inbound of an already-written config, so the tunnel
    /// can be retried IPv4-only after the core refused to start (#81). Rewriting the file is used
    /// rather than rebuilding the config so this works the same for whichever core wrote it. Returns
    /// false when there was no IPv6 address to remove or the file could not be rewritten, in which
    /// case the caller reports the original failure instead of retrying pointlessly.
    /// </summary>
    internal static bool TryRemoveTunIpv6Address(string configPath)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(configPath));
            var inbounds = root?["inbounds"]?.AsArray();
            if (inbounds == null)
            {
                return false;
            }

            var changed = false;
            foreach (var inbound in inbounds)
            {
                if (inbound?["address"] is not JsonArray addresses)
                {
                    continue;
                }

                // IPv6 literals are the ones carrying a colon; keep everything else untouched.
                var ipv4Only = addresses
                    .Select(a => a?.GetValue<string>())
                    .Where(a => !string.IsNullOrEmpty(a) && !a!.Contains(':', StringComparison.Ordinal))
                    .ToList();
                if (ipv4Only.Count == addresses.Count || ipv4Only.Count == 0)
                {
                    continue;
                }

                var replacement = new JsonArray();
                foreach (var address in ipv4Only)
                {
                    replacement.Add(address);
                }

                inbound["address"] = replacement;
                changed = true;
            }

            if (!changed)
            {
                return false;
            }

            File.WriteAllText(configPath, root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Whether this machine has a usable IPv6 stack. When IPv6 is switched off in Windows, assigning
    /// an IPv6 address to the TUN adapter fails with "set ipv6 address: Element not found" and
    /// sing-box aborts the whole tunnel, so the connection dropped seconds after Tor came up (#81).
    /// In that case the tunnel is built IPv4-only, which loses nothing: with IPv6 disabled there is
    /// no IPv6 traffic to carry.
    /// </summary>
    internal static bool HasUsableIpv6(Action<string>? log = null)
    {
        try
        {
            if (Socket.OSSupportsIPv6)
            {
                return true;
            }

            log?.Invoke("IPv6 is disabled on this system; building the tunnel without an IPv6 address.");
            return false;
        }
        catch
        {
            // If the probe itself fails, keep the previous behaviour rather than silently changing it.
            return true;
        }
    }

    private static bool TryReadIntFromFile(string path, out int value)
    {
        try
        {
            var raw = File.ReadAllText(path).Trim();
            return int.TryParse(raw, out value);
        }
        catch
        {
            value = default;
            return false;
        }
    }

    private string ReadPrivilegedLogTail()
    {
        var logPath = _privilegedLogPath;
        if (string.IsNullOrWhiteSpace(logPath) || !File.Exists(logPath))
        {
            return "(no output captured)";
        }

        try
        {
            var lines = File.ReadAllLines(logPath);
            if (lines.Length == 0)
            {
                return "(no output captured)";
            }

            var take = Math.Min(lines.Length, 20);
            return string.Join("\n", lines[^take..]);
        }
        catch
        {
            return "(no output captured)";
        }
    }

    private void CleanupPrivilegedStateFiles()
    {
        foreach (var path in new[]
                 {
                     _privilegedSupervisorPidPath,
                     _privilegedCorePidPath,
                     _privilegedExitCodePath,
                     _privilegedLogPath,
                     _privilegedRunnerScriptPath,
                     _privilegedStopMarkerPath,
                     _privilegedStartedMarkerPath
                 })
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch
            {
            }
        }
    }

    private void ClearPrivilegedState()
    {
        KillPrivilegedLauncherProcess();
        _privilegedSessionDir = null;
        _privilegedRunnerScriptPath = null;
        _privilegedLogPath = null;
        _privilegedSupervisorPidPath = null;
        _privilegedCorePidPath = null;
        _privilegedExitCodePath = null;
        _privilegedCoreMode = null;
        _privilegedTunInterface = null;
        _privilegedManagesOnionResolver = false;
        _privilegedStopMarkerPath = null;
        _privilegedStartedMarkerPath = null;
        _privilegedConfigKey = null;
        _privilegedLogOffset = 0;
    }

    private void SignalPrivilegedStop()
    {
        var stopMarkerPath = _privilegedStopMarkerPath;
        if (string.IsNullOrWhiteSpace(stopMarkerPath))
        {
            return;
        }

        try
        {
            File.WriteAllText(stopMarkerPath, "stop");
        }
        catch
        {
        }
    }

    /// <summary>
    /// Builds a self-contained runner script that includes setup tasks, SOCKS port wait,
    /// VPN core launch, and monitoring. It runs SYNCHRONOUSLY as root inside its launcher (osascript
    /// on macOS, pkexec on Linux) so the launcher stays alive for the full VPN session. On Linux it
    /// also stops the core when the app's process is gone, so a crashed OnionHop does not leave a
    /// root tunnel running that nothing can stop without a password (#90).
    /// </summary>
    internal static string BuildPrivilegedRunnerScript(
        string sessionDir,
        string workDir,
        string vpnCorePath,
        string configPath,
        string logPath,
        string supervisorPidPath,
        string corePidPath,
        string exitCodePath,
        string stopMarkerPath,
        string startedMarkerPath,
        int socksPort,
        string tunInterface,
        int startupDelayMs,
        bool manageOnionResolver,
        string? onionDnsNameServer,
        bool linux = false,
        int appPid = 0)
    {
        var startupSeconds = Math.Max(1, startupDelayMs / 1000);
        const int readyTimeoutSeconds = 420;
        var quotedTun = MacAuthorization.QuoteShellArgument(tunInterface);
        var xrayRouteSetup = string.IsNullOrWhiteSpace(tunInterface)
            ? string.Empty
            : linux
                ? $$"""
                    ip route add 0.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    ip route add 128.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    """
                : $$"""
                    /sbin/route add -net 0.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    /sbin/route add -net 128.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    """;
        var xrayRouteCleanup = string.IsNullOrWhiteSpace(tunInterface)
            ? string.Empty
            : linux
                ? $$"""
                    ip route del 0.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    ip route del 128.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    """
                : $$"""
                    /sbin/route delete -net 0.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    /sbin/route delete -net 128.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    """;
        // /etc/resolver is how macOS sends one domain to its own name server; Linux has no such file.
        var onionResolverSetup = manageOnionResolver && !linux
            ? $$"""
                mkdir -p /etc/resolver
                printf 'nameserver %s\nport 53\n' {{MacAuthorization.QuoteShellArgument(string.IsNullOrWhiteSpace(onionDnsNameServer) ? "127.0.0.1" : onionDnsNameServer.Trim())}} > /etc/resolver/onion
                chmod 644 /etc/resolver/onion
                """
            : string.Empty;
        var onionResolverCleanup = manageOnionResolver && !linux
            ? "rm -f /etc/resolver/onion"
            : string.Empty;
        // On Linux OnionHop starts the runner only once Tor's SOCKS port answers, and nc is not on
        // every system, so the wait is macOS only.
        var socksWait = linux
            ? string.Empty
            : $$"""
                # Wait for Tor SOCKS port to become available.
                DEADLINE=$(($(date +%s) + {{readyTimeoutSeconds}}))
                while :; do
                  if [ -f {{MacAuthorization.QuoteShellArgument(stopMarkerPath)}} ]; then
                    printf '%s\n' 130 > {{MacAuthorization.QuoteShellArgument(exitCodePath)}}
                    exit 0
                  fi
                  if /usr/bin/nc -z 127.0.0.1 {{socksPort}} >/dev/null 2>&1; then
                    break
                  fi
                  if [ "$(date +%s)" -ge "$DEADLINE" ]; then
                    printf 'Timed out waiting for Tor SOCKS port %s\n' {{socksPort}} >> {{MacAuthorization.QuoteShellArgument(logPath)}}
                    printf '%s\n' 124 > {{MacAuthorization.QuoteShellArgument(exitCodePath)}}
                    exit 0
                  fi
                  sleep 1
                done
                """;
        var appWatch = appPid > 0
            ? $$"""
                if ! kill -0 {{appPid}} 2>/dev/null; then
                  : > {{MacAuthorization.QuoteShellArgument(stopMarkerPath)}}
                fi
                """
            : string.Empty;

        return $$"""
            #!/bin/sh
            # Do NOT use set -e: any command failure would kill the entire privileged
            # runner before it can write the exit-code file back to the user process.
            # Use set -u to catch typos but never set -e.
            set -u
            umask 022

            # Signal that authorization was granted and script is running.
            printf '' > {{MacAuthorization.QuoteShellArgument(startedMarkerPath)}}
            mkdir -p {{MacAuthorization.QuoteShellArgument(sessionDir)}}
            rm -f {{MacAuthorization.QuoteShellArgument(supervisorPidPath)}} {{MacAuthorization.QuoteShellArgument(corePidPath)}} {{MacAuthorization.QuoteShellArgument(exitCodePath)}} {{MacAuthorization.QuoteShellArgument(stopMarkerPath)}}
            : > {{MacAuthorization.QuoteShellArgument(logPath)}}

            # Record our PID as the supervisor.
            printf '%s\n' "$$" > {{MacAuthorization.QuoteShellArgument(supervisorPidPath)}}

            # Setup: configure .onion DNS resolver if needed.
            {{onionResolverSetup}}

            # Cleanup handler for graceful exit.
            cleanup() {
              :
              {{xrayRouteCleanup}}
              {{onionResolverCleanup}}
            }
            trap cleanup EXIT

            cd {{MacAuthorization.QuoteShellArgument(workDir)}} || exit 1

            {{socksWait}}

            # Start VPN core.
            {{MacAuthorization.QuoteShellArgument(vpnCorePath)}} run -c {{MacAuthorization.QuoteShellArgument(configPath)}} >> {{MacAuthorization.QuoteShellArgument(logPath)}} 2>&1 &
            CORE_PID=$!
            printf '%s\n' "$CORE_PID" > {{MacAuthorization.QuoteShellArgument(corePidPath)}}
            sleep {{startupSeconds}}
            {{xrayRouteSetup}}

            # Monitor VPN core, checking for stop signal.
            while kill -0 "$CORE_PID" 2>/dev/null; do
              {{appWatch}}
              if [ -f {{MacAuthorization.QuoteShellArgument(stopMarkerPath)}} ]; then
                kill "$CORE_PID" 2>/dev/null || true
                sleep 1
                kill -9 "$CORE_PID" 2>/dev/null || true
              fi
              sleep 1
            done
            wait "$CORE_PID" 2>/dev/null
            EXIT_CODE=$?
            printf '%s\n' "$EXIT_CODE" > {{MacAuthorization.QuoteShellArgument(exitCodePath)}}
            # Always exit 0: the real exit code is communicated via the exit code file.
            # If we exit non-zero, AppleScript's "do shell script" throws an error and
            # osascript dies with code 1, losing the actual exit code.
            exit 0
            """;
    }

    internal static string BuildPrivilegedStopScript(
        string? supervisorPidPath,
        string? corePidPath,
        string? exitCodePath,
        string? coreMode,
        bool manageOnionResolver,
        string? tunInterface,
        bool linux = false)
    {
        var quotedTun = MacAuthorization.QuoteShellArgument(tunInterface ?? string.Empty);
        var deleteRoutes = string.Equals(coreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal) &&
                           !string.IsNullOrWhiteSpace(tunInterface)
            ? linux
                ? $$"""
                    ip route del 0.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    ip route del 128.0.0.0/1 dev {{quotedTun}} >/dev/null 2>&1 || true
                    """
                : $$"""
                    /sbin/route delete -net 0.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    /sbin/route delete -net 128.0.0.0/1 -interface {{quotedTun}} >/dev/null 2>&1 || true
                    """
            : string.Empty;
        var removeOnionResolver = manageOnionResolver && !linux
            ? "rm -f /etc/resolver/onion\n"
            : string.Empty;

        return $$"""
            #!/bin/sh
            set -eu
            {{deleteRoutes}}
            {{removeOnionResolver}}
            if [ -f {{MacAuthorization.QuoteShellArgument(corePidPath ?? string.Empty)}} ]; then
              CORE_PID=$(cat {{MacAuthorization.QuoteShellArgument(corePidPath ?? string.Empty)}} 2>/dev/null || true)
              if [ -n "$CORE_PID" ]; then
                kill "$CORE_PID" 2>/dev/null || true
                sleep 1
                kill -9 "$CORE_PID" 2>/dev/null || true
              fi
            fi
            if [ -f {{MacAuthorization.QuoteShellArgument(supervisorPidPath ?? string.Empty)}} ]; then
              SUPERVISOR_PID=$(cat {{MacAuthorization.QuoteShellArgument(supervisorPidPath ?? string.Empty)}} 2>/dev/null || true)
              if [ -n "$SUPERVISOR_PID" ]; then
                kill "$SUPERVISOR_PID" 2>/dev/null || true
              fi
            fi
            rm -f {{MacAuthorization.QuoteShellArgument(corePidPath ?? string.Empty)}} {{MacAuthorization.QuoteShellArgument(supervisorPidPath ?? string.Empty)}} {{MacAuthorization.QuoteShellArgument(exitCodePath ?? string.Empty)}}
            """;
    }

    private sealed record VpnLaunchArtifacts(
        string VpnCoreMode,
        string VpnCorePath,
        string VpnCoreLabel,
        string WorkDir,
        string ConfigPath,
        int StartupDelayMs,
        string ConfigKey);

    private static string NormalizeTunCoreMode(string? value)
    {
        return string.Equals(value, OnionHopConnectOptions.TunCoreXray, StringComparison.OrdinalIgnoreCase)
            ? OnionHopConnectOptions.TunCoreXray
            : OnionHopConnectOptions.TunCoreSingBox;
    }

    /// <summary>
    /// Refuses to launch a VPN core binary that resolves outside the app's own install/runtime
    /// directories. The elevated Windows helper runs these paths, and they arrive over IPC, so this
    /// stops a caller that can reach the helper from turning it into "run any binary, elevated".
    /// Enforced on Windows only (the elevated helper is Windows-specific; other platforms prompt for
    /// privilege per launch). Legitimate paths are always under the OnionHop base/runtime directory.
    /// </summary>
    private static void EnsureTrustedCoreBinary(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("Refusing to launch VPN core: path was empty.");
        }

        var full = Path.GetFullPath(path);
        foreach (var root in GetTrustedBinaryRoots())
        {
            var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (full.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        throw new InvalidOperationException($"Refusing to launch VPN core from an untrusted location: {full}");
    }

    private static IEnumerable<string> GetTrustedBinaryRoots()
    {
        var roots = new List<string?>
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(Environment.ProcessPath),
        };

        try { roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnionHop")); } catch { }
        try { roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnionHop")); } catch { }

        foreach (var r in roots)
        {
            if (!string.IsNullOrWhiteSpace(r))
            {
                yield return Path.GetFullPath(r);
            }
        }
    }

    /// <summary>
    /// Picks the TUN adapter name for a launch. On Windows each connect gets a fresh, unique name so
    /// a leftover "OnionHop" Wintun adapter from a previous session that is still being torn down
    /// (Wintun removal is asynchronous) can never collide with the new one - which is what made a
    /// quick disconnect->reconnect FATAL with "configure tun interface: Cannot create a file when
    /// that file already exists." RemoveStaleWindowsTunAdapter still clears every "OnionHop*" adapter
    /// before each start, so stale names never accumulate. macOS keeps its fixed utun99; Linux keeps
    /// the fixed name (IFNAMSIZ caps interface names at 15 chars and there is no Wintun-style race).
    /// </summary>
    private static string ResolveTunInterfaceName()
    {
        if (OperatingSystem.IsMacOS())
        {
            return "utun99";
        }

        if (OperatingSystem.IsWindows())
        {
            return TunInterfaceName + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        return TunInterfaceName;
    }

    private async Task EnsureXrayTunRoutesAsync(CancellationToken token)
    {
        var adapter = await WaitForTunAdapterAsync(_tunInterfaceName, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        if (adapter == null)
        {
            throw new InvalidOperationException("xray TUN interface was not found. Unable to install routes.");
        }

        adapter = await EnsureXrayAdapterAddressAsync(adapter, token).ConfigureAwait(false);
        var ifIndex = adapter.InterfaceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _log($"xray route setup: using adapter '{adapter.Name}' (ifIndex={ifIndex}, ip={adapter.IPv4Address}).");
        await EnsureHalfDefaultRoutesWithRetryAsync(ifIndex, adapter.IPv4Address, token).ConfigureAwait(false);
        _log($"xray route setup: installed {RouteHalfDefaultA}/1 and {RouteHalfDefaultB}/1 via ifIndex={ifIndex}.");
        _xrayRoutesApplied = true;
    }

    private void RemoveXrayTunRoutes()
    {
        try
        {
            var adapter = TryFindTunAdapter(_tunInterfaceName, preferExactName: false);
            if (adapter == null)
            {
                _xrayRoutesApplied = false;
                return;
            }

            var ifIndex = adapter.InterfaceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            RunRoute($"DELETE {RouteHalfDefaultA} MASK 128.0.0.0 IF {ifIndex}", allowFailure: true);
            RunRoute($"DELETE {RouteHalfDefaultB} MASK 128.0.0.0 IF {ifIndex}", allowFailure: true);
        }
        catch (Exception ex)
        {
            _log($"xray route cleanup failed: {ex.Message}");
        }
        finally
        {
            _xrayRoutesApplied = false;
        }
    }

    private async Task<TunAdapterInfo?> WaitForTunAdapterAsync(string expectedName, TimeSpan timeout, CancellationToken token)
    {
        var started = DateTime.UtcNow;
        TunAdapterInfo? fallback = null;
        TunAdapterInfo? preferred = null;
        string? lastPreferredKey = null;
        var preferredStableSamples = 0;

        while (DateTime.UtcNow - started < timeout)
        {
            token.ThrowIfCancellationRequested();

            preferred = TryFindTunAdapter(expectedName, preferExactName: true);
            if (preferred is { HasUsableIpv4: true })
            {
                var preferredKey = $"{preferred.InterfaceIndex}:{preferred.IPv4Address}";
                preferredStableSamples = string.Equals(lastPreferredKey, preferredKey, StringComparison.Ordinal)
                    ? preferredStableSamples + 1
                    : 1;
                lastPreferredKey = preferredKey;

                // Give Xray a moment to remove any stale adapters before we bind routes.
                if (preferredStableSamples >= 2)
                {
                    return preferred;
                }
            }
            else
            {
                preferredStableSamples = 0;
                lastPreferredKey = null;
            }

            var candidate = TryFindTunAdapter(expectedName, preferExactName: false);
            if (candidate != null)
            {
                fallback = candidate;

                // If no exact-name adapter appears, tolerate suffixed adapter names.
                if (preferred == null && candidate.HasUsableIpv4 && DateTime.UtcNow - started >= TimeSpan.FromSeconds(4))
                {
                    return candidate;
                }
            }

            await Task.Delay(250, token).ConfigureAwait(false);
        }

        if (preferred is { HasUsableIpv4: true })
        {
            return preferred;
        }

        if (fallback is { HasUsableIpv4: true })
        {
            return fallback;
        }

        return preferred ?? fallback;
    }

    private static TunAdapterInfo? TryFindTunAdapter(string expectedName, bool preferExactName)
    {
        var candidates = new List<(TunAdapterInfo Adapter, int Score)>();
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch
        {
            return null;
        }

        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus is OperationalStatus.Down or OperationalStatus.NotPresent)
            {
                continue;
            }

            IPInterfaceProperties props;
            IPv4InterfaceProperties? ipv4;
            try
            {
                props = nic.GetIPProperties();
                ipv4 = props.GetIPv4Properties();
            }
            catch
            {
                continue;
            }

            if (ipv4 == null)
            {
                continue;
            }

            IPAddress? tunIp;
            IPAddress? anyIpv4;
            try
            {
                tunIp = props.UnicastAddresses
                    .Select(address => address.Address)
                    .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && IsTunIpv4(address));
                anyIpv4 = props.UnicastAddresses
                    .Select(address => address.Address)
                    .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));
            }
            catch
            {
                continue;
            }

            var nameEquals = string.Equals(nic.Name, expectedName, StringComparison.OrdinalIgnoreCase);
            var descriptionEquals = string.Equals(nic.Description, expectedName, StringComparison.OrdinalIgnoreCase);
            var nameStartsWith = nic.Name.StartsWith(expectedName, StringComparison.OrdinalIgnoreCase);
            var descriptionStartsWith = nic.Description.StartsWith(expectedName, StringComparison.OrdinalIgnoreCase);
            if (!nameEquals && !descriptionEquals && !nameStartsWith && !descriptionStartsWith)
            {
                continue;
            }

            if (preferExactName && !nameEquals && !descriptionEquals)
            {
                continue;
            }

            var candidateIp = tunIp ?? anyIpv4;
            var candidate = new TunAdapterInfo(
                ipv4.Index,
                nic.Name,
                nic.Description,
                candidateIp?.ToString() ?? "pending",
                candidateIp != null);
            var score = 0;
            if (nameEquals)
            {
                score += 1000;
            }

            if (descriptionEquals)
            {
                score += 900;
            }

            if (nameStartsWith)
            {
                score += 300;
            }

            if (descriptionStartsWith)
            {
                score += 200;
            }

            if (tunIp != null)
            {
                score += 150;
            }

            if (anyIpv4 != null)
            {
                score += 40;
            }

            if (nic.Description.Contains("wintun", StringComparison.OrdinalIgnoreCase))
            {
                score += 250;
            }

            candidates.Add((candidate, score));
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Adapter.InterfaceIndex)
            .Select(item => item.Adapter)
            .FirstOrDefault();
    }

    private async Task<TunAdapterInfo> EnsureXrayAdapterAddressAsync(TunAdapterInfo adapter, CancellationToken token)
    {
        if (!IPAddress.TryParse(adapter.IPv4Address, out var currentIp))
        {
            return adapter;
        }

        if (!IsLinkLocalIpv4(currentIp))
        {
            return adapter;
        }

        _log($"xray route setup: adapter '{adapter.Name}' has link-local IPv4 {adapter.IPv4Address}; assigning {XrayPreferredTunAddress}/30.");
        if (!TryAssignStaticTunAddress(adapter))
        {
            _log("xray route setup: failed to assign static TUN IPv4. Continuing with link-local address.");
            return adapter;
        }

        var updated = await WaitForTunAdapterByIndexAsync(adapter.InterfaceIndex, TimeSpan.FromSeconds(6), token).ConfigureAwait(false);
        if (updated != null)
        {
            return updated;
        }

        _log("xray route setup: static TUN IPv4 assignment could not be confirmed. Continuing with current adapter state.");
        return adapter;
    }

    private bool TryAssignStaticTunAddress(TunAdapterInfo adapter)
    {
        var escapedName = adapter.Name.Replace("\"", "\\\"", StringComparison.Ordinal);
        var commands = new[]
        {
            $"interface ipv4 set address name=\"{escapedName}\" source=static address={XrayPreferredTunAddress} mask={XrayPreferredTunMask} gateway=none store=active",
            $"interface ip set address name=\"{escapedName}\" static {XrayPreferredTunAddress} {XrayPreferredTunMask} none",
            $"interface ipv4 set address interface={adapter.InterfaceIndex} source=static address={XrayPreferredTunAddress} mask={XrayPreferredTunMask} gateway=none store=active"
        };

        foreach (var args in commands)
        {
            if (RunNetsh(args, allowFailure: true))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<TunAdapterInfo?> WaitForTunAdapterByIndexAsync(int interfaceIndex, TimeSpan timeout, CancellationToken token)
    {
        var started = DateTime.UtcNow;
        TunAdapterInfo? fallback = null;
        while (DateTime.UtcNow - started < timeout)
        {
            token.ThrowIfCancellationRequested();
            var adapter = TryFindTunAdapterByIndex(interfaceIndex);
            if (adapter != null)
            {
                fallback = adapter;
                if (adapter.HasUsableIpv4 && IPAddress.TryParse(adapter.IPv4Address, out var ip) && !IsLinkLocalIpv4(ip))
                {
                    return adapter;
                }
            }

            await Task.Delay(250, token).ConfigureAwait(false);
        }

        return fallback;
    }

    private static TunAdapterInfo? TryFindTunAdapterByIndex(int interfaceIndex)
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch
        {
            return null;
        }

        foreach (var nic in interfaces)
        {
            if (nic.OperationalStatus is OperationalStatus.Down or OperationalStatus.NotPresent)
            {
                continue;
            }

            IPInterfaceProperties props;
            IPv4InterfaceProperties? ipv4;
            try
            {
                props = nic.GetIPProperties();
                ipv4 = props.GetIPv4Properties();
            }
            catch
            {
                continue;
            }

            if (ipv4 == null || ipv4.Index != interfaceIndex)
            {
                continue;
            }

            var ipv4Address = props.UnicastAddresses
                .Select(address => address.Address)
                .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

            return new TunAdapterInfo(
                ipv4.Index,
                nic.Name,
                nic.Description,
                ipv4Address?.ToString() ?? "pending",
                ipv4Address != null);
        }

        return null;
    }

    private async Task EnsureHalfDefaultRoutesWithRetryAsync(string ifIndex, string adapterIpv4Address, CancellationToken token)
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= 8; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                UpsertHalfDefaultRoute(RouteHalfDefaultA, ifIndex, adapterIpv4Address);
                UpsertHalfDefaultRoute(RouteHalfDefaultB, ifIndex, adapterIpv4Address);
                return;
            }
            catch (Exception ex)
            {
                lastError = ex;
                _log($"xray route setup attempt {attempt}/8 failed: {ex.Message}");
                if (attempt < 8)
                {
                    await Task.Delay(300, token).ConfigureAwait(false);
                }
            }
        }

        throw new InvalidOperationException(lastError?.Message ?? "Failed to install Xray routes.");
    }

    private static bool IsTunIpv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 172 && bytes[1] == 19;
    }

    private static bool IsLinkLocalIpv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }

    private static string? ResolvePrimaryIpv4Address()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("1.1.1.1", 53);
            if (socket.LocalEndPoint is IPEndPoint endpoint &&
                endpoint.Address.AddressFamily == AddressFamily.InterNetwork &&
                !IPAddress.IsLoopback(endpoint.Address))
            {
                return endpoint.Address.ToString();
            }
        }
        catch
        {
        }

        try
        {
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == OperationalStatus.Up &&
                              nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                              nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel);

            foreach (var nic in candidates)
            {
                var properties = nic.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                    !IPAddress.Any.Equals(g.Address) &&
                    !IPAddress.None.Equals(g.Address));

                if (!hasGateway)
                {
                    continue;
                }

                var address = properties.UnicastAddresses
                    .Select(item => item.Address)
                    .FirstOrDefault(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                                          !IPAddress.IsLoopback(ip));

                if (address != null)
                {
                    return address.ToString();
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private void UpsertHalfDefaultRoute(string destination, string ifIndex, string adapterIpv4Address)
    {
        var preferredGateway = ResolveRouteGateway(adapterIpv4Address);
        _log($"xray route setup: installing {destination}/1 via gateway {preferredGateway} on ifIndex={ifIndex} (metric {XrayRouteMetric}).");
        if (TryUpsertHalfDefaultRoute(destination, ifIndex, preferredGateway))
        {
            return;
        }

        if (!string.Equals(preferredGateway, "0.0.0.0", StringComparison.Ordinal) &&
            TryUpsertHalfDefaultRoute(destination, ifIndex, "0.0.0.0"))
        {
            _log($"xray route setup: falling back to on-link gateway for {destination}/1.");
            return;
        }

        throw new InvalidOperationException($"Unable to install route for {destination}/1 via interface {ifIndex}.");
    }

    private bool TryUpsertHalfDefaultRoute(string destination, string ifIndex, string gateway)
    {
        var changeArgs = $"CHANGE {destination} MASK 128.0.0.0 {gateway} IF {ifIndex} METRIC {XrayRouteMetric}";
        if (RunRoute(changeArgs, allowFailure: true))
        {
            return true;
        }

        var addArgs = $"ADD {destination} MASK 128.0.0.0 {gateway} IF {ifIndex} METRIC {XrayRouteMetric}";
        return RunRoute(addArgs, allowFailure: true);
    }

    private static string ResolveRouteGateway(string adapterIpv4Address)
    {
        if (IPAddress.TryParse(adapterIpv4Address, out var address) &&
            address.AddressFamily == AddressFamily.InterNetwork &&
            !IPAddress.IsLoopback(address) &&
            !IsLinkLocalIpv4(address))
        {
            var peer = TryGetPointToPointPeer(address);
            if (peer != null)
            {
                return peer.ToString();
            }

            return address.ToString();
        }

        return "0.0.0.0";
    }

    private static IPAddress? TryGetPointToPointPeer(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return null;
        }

        // OnionHop assigns /30 on xray TUN. The peer is the other host address in that /30.
        // Example: 172.19.0.1 <-> 172.19.0.2
        var last = bytes[3];
        if (last == 1 || last == 2)
        {
            bytes[3] = last == 1 ? (byte)2 : (byte)1;
            return new IPAddress(bytes);
        }

        var hostPart = last & 0b11;
        if (hostPart == 1)
        {
            bytes[3] = (byte)(last + 1);
            return new IPAddress(bytes);
        }

        if (hostPart == 2)
        {
            bytes[3] = (byte)(last - 1);
            return new IPAddress(bytes);
        }

        return null;
    }

    private bool RunRoute(string args, bool allowFailure)
    {
        var psi = new ProcessStartInfo("route", args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc == null)
        {
            if (allowFailure)
            {
                return false;
            }

            throw new InvalidOperationException($"route command failed to start: {args}");
        }

        var stdOut = proc.StandardOutput.ReadToEnd();
        var stdErr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(8000);

        if (proc.ExitCode == 0)
        {
            return true;
        }

        if (allowFailure)
        {
            return false;
        }

        var combined = $"{stdOut}\n{stdErr}".Trim();
        throw new InvalidOperationException($"route {args} failed (exit {proc.ExitCode}): {combined}");
    }

    private bool RunNetsh(string args, bool allowFailure)
    {
        var psi = new ProcessStartInfo("netsh", args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc == null)
        {
            if (allowFailure)
            {
                return false;
            }

            throw new InvalidOperationException($"netsh command failed to start: {args}");
        }

        var stdOut = proc.StandardOutput.ReadToEnd();
        var stdErr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(8000);

        if (proc.ExitCode == 0)
        {
            return true;
        }

        if (allowFailure)
        {
            return false;
        }

        var combined = $"{stdOut}\n{stdErr}".Trim();
        throw new InvalidOperationException($"netsh {args} failed (exit {proc.ExitCode}): {combined}");
    }

    private sealed record TunAdapterInfo(int InterfaceIndex, string Name, string Description, string IPv4Address, bool HasUsableIpv4);
}

internal sealed class VpnLaunchConfig
{
    public string SingBoxPath { get; init; } = string.Empty;
    public string XrayPath { get; init; } = string.Empty;
    public string? WintunPath { get; init; }
    public string VpnCoreMode { get; init; } = OnionHopConnectOptions.TunCoreSingBox;
    public bool HybridRouting { get; init; }
    public bool SecureDns { get; init; }
    public int SocksPort { get; init; }
    public string DohServer { get; init; } = "cloudflare-dns.com";
    public int DohServerPort { get; init; } = 443;
    public string DohPath { get; init; } = "/dns-query";
    public bool RouteAllWebTrafficThroughTor { get; init; } = true;
    public bool BlockQuicForTorApps { get; init; } = true;
    public bool BlockUdpTraffic { get; init; } = true;
    public string TunStack { get; init; } = "mixed";
    public int? TunMtu { get; init; }
    public bool TunStrictRoute { get; init; } = true;

    /// <summary>
    /// Build the tunnel without an IPv6 address. Set after a start attempt failed with
    /// "set ipv6 address", which some Windows machines return for a freshly created tunnel adapter
    /// even when IPv6 is enabled on their normal adapters (#81).
    /// </summary>
    public bool TunDisableIpv6 { get; init; }
    public IReadOnlyList<string> TorAppProcessNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BypassAppProcessNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BypassRoutingEntries { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockRoutingEntries { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BypassCountryCodes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockCountryCodes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BypassSiteCategories { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockSiteCategories { get; init; } = Array.Empty<string>();
    public bool ManageOnionResolver { get; init; }
    public string? OnionDnsNameServer { get; init; }

    /// <summary>
    /// Windows ends the tunnel together with the OnionHop that started it, however that ends. For an
    /// OnionHop with administrator rights only: Tor ends with it, too, so nothing would get through. A
    /// tunnel of the helper must outlive the helper, because Tor belongs to the app and is still there.
    /// </summary>
    [JsonIgnore]
    public bool EndsWithOnionHop { get; init; }
    [JsonIgnore]
    public Action<Process>? ProcessStarted { get; init; }
}
