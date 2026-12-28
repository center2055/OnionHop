using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Platform;

namespace OnionHop.App.Start;

/// <summary>The two starts of the uninstaller. They open no window, so the exit code is all that it hears.</summary>
internal static class UndoStart
{
    public static int Run(StartOrder order)
    {
        try
        {
            return UndoAsync(order).GetAwaiter().GetResult() is null ? Contracts.ExitCodes.Success : Contracts.ExitCodes.Failure;
        }
        catch (Exception)
        {
            // Whatever it was, something may still be there.
            return Contracts.ExitCodes.Failure;
        }
    }

    private static async Task<Reason?> UndoAsync(StartOrder order)
    {
        await using var helper = TunnelHost.OfThisComputer(TimeProvider.System);
        if (order == StartOrder.DisableTorOnlyMode) return await EarlierSession.EndTorOnlyAsync(helper, CancellationToken.None);

        using var computer = new ThisComputer(AppContext.BaseDirectory, preview: false, TimeProvider.System, _ => { });
        return await EarlierSession.UndoAsync(computer.Parts.SystemProxy, helper, TimeProvider.System, sparesOthers: false, sparesOldVersion: AppStart.IsPreview, CancellationToken.None);
    }
}
