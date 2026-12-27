using Avalonia.Controls;

namespace OnionHop.App.Bridges;

internal sealed partial class BridgesView : UserControl
{
    public BridgesView() => InitializeComponent();

    /// <summary>Whoever comes back finds the bridge in use, which stands on top of the list.</summary>
    public void ScrollToTop()
    {
        if (Table.Scroll is { } scroll) scroll.Offset = default;
    }
}
