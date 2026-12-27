using Avalonia.Automation;
using Avalonia.Controls;

namespace OnionHop.App.Shell;

/// <summary>
/// The buttons of the window when it has no title bar of the system. They always have the size that Windows gives them,
/// also with large letters.
/// </summary>
internal sealed partial class CaptionButtons : StackPanel
{
    public CaptionButtons(Window window)
    {
        InitializeComponent();
        MinimizeButton.Click += (_, _) => window.WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => window.Close();
        window.PropertyChanged += (_, change) =>
        {
            if (change.Property == Window.WindowStateProperty) Show(window.WindowState == WindowState.Maximized);
        };
        Show(window.WindowState == WindowState.Maximized);
    }

    private void Show(bool isMaximized)
    {
        var (sign, name) = isMaximized ? ("RestoreSign", "window.restore") : ("MaximizeSign", "window.maximize");
        MaximizeButton.Bind(ContentControl.ContentProperty, Resources.GetResourceObservable(sign));
        MaximizeButton.Bind(AutomationProperties.NameProperty, Resources.GetResourceObservable(name));
        MaximizeButton.Bind(ToolTip.TipProperty, Resources.GetResourceObservable(name));
    }
}
