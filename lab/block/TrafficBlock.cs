namespace OnionHop.Lab.Block;

/// <summary>The whole block: filters for everything on this computer, spare routes for the virtual machines behind it.</summary>
public static class TrafficBlock
{
    public static void TurnOn(BlockRequest request)
    {
        using var engine = new FilterEngine();
        engine.TurnOn(request);
        if (request.SpareRoutes) { SpareRoutes.Add(); } else { SpareRoutes.Remove(); }
    }

    /// <summary>The routes go first: if this is interrupted, what is left is closed and not half open.</summary>
    public static void TurnOff()
    {
        SpareRoutes.Remove();
        using var engine = new FilterEngine();
        engine.TurnOff();
    }

    public static BlockReport Read()
    {
        using var engine = new FilterEngine();
        var report = engine.Read();
        var routes = SpareRoutes.Read().Count;
        var expected = report.Request is { SpareRoutes: true } ? SpareRoutes.Count : 0;
        return routes == expected
            ? report
            : report with { State = BlockState.Damaged, Differences = [.. report.Differences, $"spare routes: {routes} instead of {expected}"] };
    }
}
