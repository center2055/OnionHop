using OnionHop.Core;

namespace OnionHop.App.Start;

/// <summary>What the arguments ask for. The installer, the uninstaller and the automatic start pass them.</summary>
internal enum StartOrder
{
    Open,

    /// <summary>Only the sign in the tray. If OnionHop runs already, nothing happens.</summary>
    OpenInTray,

    /// <summary>Ends the OnionHop that is running, so that its files can be replaced.</summary>
    ShutdownExisting,

    /// <summary>Both undo something and never open a window. What they undo does not exist in V4 yet.</summary>
    DisableTorOnlyMode,
    RemoveLeftovers,
}

internal static class StartOrders
{
    private static readonly IReadOnlyDictionary<string, StartOrder> Known = new Dictionary<string, StartOrder>(StringComparer.OrdinalIgnoreCase)
    {
        [Contracts.StartArguments.DisableTorOnlyMode] = StartOrder.DisableTorOnlyMode,
        [Contracts.StartArguments.RemoveLeftovers] = StartOrder.RemoveLeftovers,
        [Contracts.StartArguments.ShutdownExisting] = StartOrder.ShutdownExisting,
        [Contracts.StartArguments.Minimized] = StartOrder.OpenInTray,
    };

    /// <summary>Unknown arguments are left alone: macOS and some desktops add their own.</summary>
    public static StartOrder Of(IEnumerable<string> arguments) =>
        arguments.Select(argument => Known.GetValueOrDefault(argument)).Append(StartOrder.Open).Max();
}
