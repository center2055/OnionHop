using System.Runtime.Versioning;
using Microsoft.Win32;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Windows;

/// <summary>Filters for this computer itself, and spare routes and a rule for the virtual machines behind it.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsBlock(SystemTool tools) : IBlock
{
    private const string MachineRule = "OnionHop block, home network";
    private const string HomeForMachines = "'10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16', '169.254.0.0/16', '224.0.0.0/4'";
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";

    private const string RemoveMachineRule = $"Get-NetFirewallHyperVRule -PolicyStore ActiveStore | Where-Object Name -eq '{MachineRule}' | Remove-NetFirewallHyperVRule";

    /// <summary>Linux inside Windows, in its new and its old form, and Hyper-V.</summary>
    private static IReadOnlyList<string> ServicesOfMachines { get; } = ["WSLService", "LxssManager", "vmms"];

    public void Set(BlockRequest request)
    {
        // The sign first: a block without one would be found only by an administrator.
        using (var sign = Registry.LocalMachine.CreateSubKey(BlockSign.Key, writable: true, RegistryOptions.Volatile)) sign.SetValue(BlockSign.OnlyApps, SignFor(request), RegistryValueKind.DWord);
        using (var filters = new FilterEngine()) filters.Set(request);

        // Virtual machines are none of the chosen programs.
        if (request.Only is null) SpareRoutes.Add();
        else SpareRoutes.Remove();
    }

    public BlockReport Read()
    {
        using var filters = new FilterEngine();
        var report = filters.Read();
        string[] problems = [.. report.Problems, .. SpareRoutes.Problems(areWanted: report.Request is { Only: null }), .. ProblemsOfSign(report.Request)];
        return problems.Length == 0 ? report : new(BlockState.Damaged, report.Request, problems);
    }

    /// <summary>The routes go first: if this is broken off, what is left is closed and not half open.</summary>
    public void Remove()
    {
        SpareRoutes.Remove();
        using (var filters = new FilterEngine()) filters.Remove();
        Registry.LocalMachine.DeleteSubKey(BlockSign.Key, throwOnMissingSubKey: false);
    }

    public unsafe ulong FindAdapter(string name)
    {
        ulong number;
        fixed (char* text = name)
        {
            return Native.ConvertInterfaceAliasToLuid(text, &number) == 0 ? number : 0;
        }
    }

    public async Task<bool> CloseHomeOfMachinesAsync(CancellationToken cancel)
    {
        if (!HasMachines()) return false;
        await RunAsync($"""
            {RemoveMachineRule}
            New-NetFirewallHyperVRule -Name '{MachineRule}' -DisplayName '{MachineRule}' -Direction Outbound -Action Block -Enabled True -PolicyStore ActiveStore -RemoteAddresses {HomeForMachines} | Out-Null
            """, cancel).ConfigureAwait(false);
        return true;
    }

    public Task OpenHomeOfMachinesAsync() => RunAsync($"""
        if (-not (Get-Command Get-NetFirewallHyperVRule -ErrorAction SilentlyContinue)) {"{ exit 0 }"}
        {RemoveMachineRule}
        """, CancellationToken.None);

    private static int SignFor(BlockRequest request) => request.Only is null ? 0 : 1;

    /// <summary>A tool that tidies up the registry can take it away, and then no later start of the app would find the block.</summary>
    private static IEnumerable<string> ProblemsOfSign(BlockRequest? request)
    {
        if (request is null) return [];
        using var sign = Registry.LocalMachine.OpenSubKey(BlockSign.Key);
        return sign?.GetValue(BlockSign.OnlyApps) is int value && value == SignFor(request) ? [] : ["The sign is missing."];
    }

    private static bool HasMachines() => ServicesOfMachines.Any(service =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(Services + service);
        return key is not null;
    });

    private async Task RunAsync(string script, CancellationToken cancel)
    {
        var (exitCode, said) = await tools.RunScriptAsync(script, cancel).ConfigureAwait(false);
        if (exitCode != 0) throw new IOException($"The firewall for virtual machines does not take a rule: {string.Join(' ', said)}");
    }
}
