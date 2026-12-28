using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>
/// One line. It stays the same while its rule changes, so that the keyboard does not lose the button that it is on.
/// </summary>
/// <param name="ui">What it shows.</param>
/// <param name="take">Gives the rule another way.</param>
internal abstract partial class RuleRow(RuleUi ui, Action<TrafficPath> take) : ObservableObject
{
    public RuleUi Ui { get; set => SetProperty(ref field, value); } = ui;

    [RelayCommand]
    private void Take(TrafficPath way) => take(way);
}

/// <summary>A line of the list with programs.</summary>
internal sealed class AppRow(AppMatcher app, RuleUi ui, Action<TrafficPath> take) : RuleRow(ui, take)
{
    public AppMatcher App => app;
}

/// <summary>A line of the list with websites. It can be removed right there.</summary>
internal sealed partial class SiteRow(SiteRule site, RuleUi ui, Action<TrafficPath> take, Action remove) : RuleRow(ui, take)
{
    public SiteRule Site => site;

    [RelayCommand]
    private void Remove() => remove();
}
