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
}
