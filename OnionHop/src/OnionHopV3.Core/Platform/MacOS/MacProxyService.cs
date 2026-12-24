using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using OnionHopV3.Core.Platform;

namespace OnionHopV3.Core.Platform.MacOS;

internal sealed class MacProxyService : IProxyService
{
    private readonly Func<string, (bool Success, string Output)> _networkSetup;
    private readonly List<ServiceSnapshot> _snapshots = [];
    private bool _applied;

    public MacProxyService()
        : this(RunNetworkSetupCommand)
    {
    }

    /// <summary>Tests pass their own stand-in for networksetup.</summary>
    internal MacProxyService(Func<string, (bool Success, string Output)> networkSetup) => _networkSetup = networkSetup;

    public bool IsApplied => _applied;

    // Stale-leftover healing is Windows-specific for now: the WinINET registry persists a crashed
    // session's proxy across reboots, while networksetup state is restored per service snapshot.
    /// <summary>
    /// Not implemented here: the Windows registry case is the one that silently reverts. If this
    /// platform ever gains the same failure mode, mirror the Windows implementation.
    /// </summary>
    public bool ReapplyIfLost(int socksPort, int? httpPort, Action<string> log) => false;

    public bool ClearStaleTorProxy(Action<string> log) => false;
    public string? GetEnabledSystemProxy() => null;

    public void ApplyTorProxy(int socksPort, int? httpPort, Action<string> log)
    {
        if (MacSwiftHelper.TryRun(BuildSwiftProxyArgs("proxy apply", socksPort, httpPort), log))
        {
            _applied = true;
            return;
        }

        var services = GetNetworkServices();
        if (services.Count == 0)
        {
            log("Proxy setup: no active macOS network services found.");
            return;
        }

        _snapshots.Clear();
        foreach (var service in services)
        {
            var socks = ReadProxyState("-getsocksfirewallproxy", service);
            // Our own Tor has this port now, so where it is already set, an earlier session left it behind when it
            // crashed or the user logged out while connected. Restoring that would leave a dead proxy.
            _snapshots.Add(IsOurs(socks, socksPort)
                ? new ServiceSnapshot(service, default, default, default)
                : new ServiceSnapshot(
                    service,
                    socks,
                    ReadProxyState("-getwebproxy", service),
                    ReadProxyState("-getsecurewebproxy", service)));
        }

        var hadErrors = false;
        foreach (var service in services)
        {
            hadErrors |= !TryRunNetworkSetup($"-setsocksfirewallproxy \"{EscapeArg(service)}\" 127.0.0.1 {socksPort}");
            hadErrors |= !TryRunNetworkSetup($"-setsocksfirewallproxystate \"{EscapeArg(service)}\" on");

            if (httpPort.HasValue)
            {
                hadErrors |= !TryRunNetworkSetup($"-setwebproxy \"{EscapeArg(service)}\" 127.0.0.1 {httpPort.Value}");
                hadErrors |= !TryRunNetworkSetup($"-setsecurewebproxy \"{EscapeArg(service)}\" 127.0.0.1 {httpPort.Value}");
                hadErrors |= !TryRunNetworkSetup($"-setwebproxystate \"{EscapeArg(service)}\" on");
                hadErrors |= !TryRunNetworkSetup($"-setsecurewebproxystate \"{EscapeArg(service)}\" on");
            }
            else
            {
                hadErrors |= !TryRunNetworkSetup($"-setwebproxystate \"{EscapeArg(service)}\" off");
                hadErrors |= !TryRunNetworkSetup($"-setsecurewebproxystate \"{EscapeArg(service)}\" off");
            }
        }

        // Without the right to change them, as in a standard account, nothing was set, and Home must not say it was.
        _applied = !hadErrors || services.Any(service => IsOurs(ReadProxyState("-getsocksfirewallproxy", service), socksPort));
        if (!_applied)
        {
            log($"System proxy NOT set: macOS refused the change, which usually needs an administrator account. Programs go out directly unless you set the proxy in them: socks=127.0.0.1:{socksPort}");
        }
        else if (hadErrors)
        {
            log("Proxy setup on macOS reported command errors. Check permissions or install/use the macOS helper.");
        }
        else if (httpPort.HasValue)
        {
            log($"Proxy enabled (macOS): http/https=127.0.0.1:{httpPort.Value}, socks=127.0.0.1:{socksPort}");
        }
        else
        {
            log($"Proxy enabled (macOS): socks=127.0.0.1:{socksPort}");
        }
    }

    public void RestorePreviousProxy(Action<string> log)
    {
        if (!_applied)
        {
            return;
        }

        if (MacSwiftHelper.TryRun("proxy restore", log))
        {
            _applied = false;
            return;
        }

        var hadErrors = false;
        foreach (var snapshot in _snapshots)
        {
            hadErrors |= !RestoreProxyState(snapshot.ServiceName, snapshot.Socks, "socks");
            hadErrors |= !RestoreProxyState(snapshot.ServiceName, snapshot.Web, "web");
            hadErrors |= !RestoreProxyState(snapshot.ServiceName, snapshot.SecureWeb, "secure");
        }

        _applied = false;
        if (hadErrors)
        {
            log("Proxy restore on macOS reported command errors.");
        }
        else
        {
            log("Proxy disabled (restored previous settings).");
        }
    }

    private static string BuildSwiftProxyArgs(string command, int socksPort, int? httpPort)
    {
        if (httpPort.HasValue)
        {
            return $"{command} --socks-port {socksPort} --http-port {httpPort.Value}";
        }

        return $"{command} --socks-port {socksPort}";
    }

    private bool RestoreProxyState(string serviceName, ProxyState state, string kind)
    {
        var ok = true;
        var escapedService = EscapeArg(serviceName);
        if (!state.Enabled)
        {
            switch (kind)
            {
                case "socks":
                    ok &= TryRunNetworkSetup($"-setsocksfirewallproxystate \"{escapedService}\" off");
                    break;
                case "web":
                    ok &= TryRunNetworkSetup($"-setwebproxystate \"{escapedService}\" off");
                    break;
                case "secure":
                    ok &= TryRunNetworkSetup($"-setsecurewebproxystate \"{escapedService}\" off");
                    break;
            }

            return ok;
        }

        var host = string.IsNullOrWhiteSpace(state.Server) ? "127.0.0.1" : state.Server!;
        var port = state.Port is > 0 and <= 65535 ? state.Port.Value : 0;
        if (port <= 0)
        {
            return ok;
        }

        switch (kind)
        {
            case "socks":
                ok &= TryRunNetworkSetup($"-setsocksfirewallproxy \"{escapedService}\" {host} {port}");
                ok &= TryRunNetworkSetup($"-setsocksfirewallproxystate \"{escapedService}\" on");
                break;
            case "web":
                ok &= TryRunNetworkSetup($"-setwebproxy \"{escapedService}\" {host} {port}");
                ok &= TryRunNetworkSetup($"-setwebproxystate \"{escapedService}\" on");
                break;
            case "secure":
                ok &= TryRunNetworkSetup($"-setsecurewebproxy \"{escapedService}\" {host} {port}");
                ok &= TryRunNetworkSetup($"-setsecurewebproxystate \"{escapedService}\" on");
                break;
        }

        return ok;
    }

    private List<string> GetNetworkServices()
    {
        var output = RunNetworkSetup("-listallnetworkservices");
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Where(line => !line.StartsWith("An asterisk", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("*", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private ProxyState ReadProxyState(string command, string serviceName)
    {
        var output = RunNetworkSetup($"{command} \"{EscapeArg(serviceName)}\"");
        if (string.IsNullOrWhiteSpace(output))
        {
            return new ProxyState(false, null, null);
        }

        var enabled = output.Contains("Enabled: Yes", StringComparison.OrdinalIgnoreCase);
        var server = ParseLabelValue(output, "Server:");
        var portRaw = ParseLabelValue(output, "Port:");
        var port = int.TryParse(portRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : (int?)null;

        return new ProxyState(enabled, server, port);
    }

    private static string? ParseLabelValue(string output, string label)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(label, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var idx = trimmed.IndexOf(':');
            if (idx < 0 || idx + 1 >= trimmed.Length)
            {
                return null;
            }

            return trimmed[(idx + 1)..].Trim();
        }

        return null;
    }

    private bool TryRunNetworkSetup(string args)
    {
        return _networkSetup(args).Success;
    }

    private string RunNetworkSetup(string args)
    {
        return _networkSetup(args).Output;
    }

    private static bool IsOurs(ProxyState socks, int socksPort) =>
        socks is { Enabled: true, Server: "127.0.0.1" } && socks.Port == socksPort;

    private static (bool Success, string Output) RunNetworkSetupCommand(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("networksetup", args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                return (false, string.Empty);
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(10000);

            var output = string.Join(Environment.NewLine, new[] { stdout, stderr }
                .Where(text => !string.IsNullOrWhiteSpace(text)))
                .Trim();
            return (process.ExitCode == 0, output);
        }
        catch
        {
            return (false, string.Empty);
        }
    }

    private static string EscapeArg(string value) => value.Replace("\"", "\\\"", StringComparison.Ordinal);

    private readonly record struct ProxyState(bool Enabled, string? Server, int? Port);

    private readonly record struct ServiceSnapshot(
        string ServiceName,
        ProxyState Socks,
        ProxyState Web,
        ProxyState SecureWeb);
}
