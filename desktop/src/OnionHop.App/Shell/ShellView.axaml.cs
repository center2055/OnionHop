using Avalonia.Controls;

namespace OnionHop.App.Shell;

/// <summary>What is inside the window: the menu at the start, the page beside it.</summary>
internal sealed partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
        Outside.PointerPressed += (_, e) =>
        {
            (DataContext as ShellViewModel)?.CloseMenuCommand.Execute(null);
            e.Handled = true;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not ShellViewModel model) return;
        model.PropertyChanged += (_, change) =>
        {
            // Every page begins at its top, however far down the last one was read.
            if (change.PropertyName != nameof(ShellViewModel.Page)) return;
            PageScroll.ScrollToHome();
            Bridges.ScrollToTop();
        };
    }
}
