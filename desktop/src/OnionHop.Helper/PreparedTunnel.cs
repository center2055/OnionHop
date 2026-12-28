using System.Collections.Immutable;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper;

/// <summary>A plan that can be started: checked, with its site lists in a folder of its own.</summary>
internal sealed record PreparedTunnel(RoutingPlan Plan, string Folder, IReadOnlyDictionary<string, string> ShortPaths)
{
    public static PreparedTunnel Of(RoutingPlan plan, string folder, IComputer computer)
    {
        var shorts = new Dictionary<string, string>();
        foreach (var app in plan.Apps.Select(route => route.Matcher).Where(app => app.Kind is MatchKind.ExactPath or MatchKind.AppFolder))
        {
            // Another number of folders would be another path, and the configuration takes only one with the same.
            if (computer.ShortPath(app.Value) is { } found && Folders(found) == Folders(app.Value)) shorts[app.Value] = found;
        }

        return new PreparedTunnel(plan, folder, shorts);
    }

    /// <summary>Countries first: a category that does not fit to them is the one that has to go.</summary>
    public IReadOnlyList<string> Lists =>
        [.. Plan.Sites.OrderBy(site => site.Kind == SiteKind.Category).SelectMany(site => site.Lists).Select(list => list.Name).Distinct()];

    public PreparedTunnel WithLists(IReadOnlyCollection<string> names) => this with
    {
        Plan = Plan with { Sites = [.. Plan.Sites.Select(site => site with { Lists = [.. site.Lists.Where(list => names.Contains(list.Name))] })] },
    };

    /// <summary>
    /// The tunnel program begins again with the first address of its range, so in the same one an address that a program still
    /// has would open another site (E1). Three further and not the next one, which the app takes for its next plan.
    /// </summary>
    public PreparedTunnel WithOtherAddresses() => this with { Plan = Plan with { FakeAddressEpoch = (byte)((Plan.FakeAddressEpoch + 3) % PlanCheck.FakeAddressEpochs) } };

    public PreparedTunnel WithoutIpv6() => this with { Plan = Plan with { Options = Plan.Options with { Ipv6 = false } } };

    public async Task WriteListsAsync(TunnelSystem system, CancellationToken cancel)
    {
        var environment = Environment(system, NoSwitch);
        foreach (var list in Plan.Sites.SelectMany(site => site.Lists)) await File.WriteAllBytesAsync(environment.ListFile(list.Name), list.Content, cancel).ConfigureAwait(false);
    }

    /// <summary>By these the tunnel program finds the chosen programs.</summary>
    public AppRules AppRules(TunnelSystem system) => new(Plan.Apps, Environment(system, NoSwitch));

    /// <summary>The configuration for one start. The switch is new at each of them.</summary>
    /// <returns>The file.</returns>
    public async Task<string> WriteConfigAsync(TunnelSystem system, TorReadySwitch? torReady, CancellationToken cancel)
    {
        var file = Path.Combine(Folder, "config.json");
        await File.WriteAllTextAsync(file, SingBoxConfig.Build(Plan, Environment(system, torReady ?? NoSwitch)), cancel).ConfigureAwait(false);
        return file;
    }

    /// <summary>For a check: it opens no port.</summary>
    private static TorReadySwitch NoSwitch { get; } = new(1, "check");

    private TunnelEnvironment Environment(TunnelSystem system, TorReadySwitch torReady) =>
        new(system, CleanUp.AdapterName, Folder, ShortPaths, Mark: null, torReady);

    private static int Folders(string path) => path.Replace('/', '\\').TrimEnd('\\').Split('\\').Length;
}
