using System.Reflection;
using OnionHopV3.App.ViewModels;
using Xunit;

namespace OnionHopV3.Tests.App;

[Collection(OwnBridgesKeptTests.AppState)]
public sealed class SystemProxySwitchTests
{
    [Fact]
    public void A_click_that_could_not_set_anything_moves_the_switch_back()
    {
        using var state = new AppStateViewModel();
        // Connected, and the system has no proxy set. The field, because the property starts the lookups of a real session.
        typeof(AppStateViewModel).GetField("_isConnected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(state, true);
        state.SystemProxyEnabled = false;
        var shown = new List<bool>();
        state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(state.SystemProxyEnabled)) shown.Add(state.SystemProxyEnabled);
        };

        // A switch on screen turns itself on when it is clicked, and only a change here turns it off again.
        // The first click takes the wish back, the second asks for the proxy.
        state.ToggleSystemProxyCommand.Execute(null);
        state.ToggleSystemProxyCommand.Execute(null);

        Assert.Equal([true, false], shown);
    }
}
