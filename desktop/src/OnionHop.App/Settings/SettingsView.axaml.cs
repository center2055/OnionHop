using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace OnionHop.App.Settings;

/// <summary>Draws the page Settings.</summary>
internal sealed partial class SettingsView : UserControl
{
    private SettingsViewModel? _model;

    public SettingsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as SettingsViewModel;
        if (_model is not null) _model.PropertyChanged += OnModelChanged;
    }

    /// <summary>The rows of a part that has just been opened are not there yet.</summary>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Wanted) && _model?.Wanted is { } row) Dispatcher.UIThread.Post(() => Show(row), DispatcherPriority.Loaded);
    }

    private void Show(RowModel row)
    {
        var parts = this.GetVisualDescendants().OfType<Control>().Where(part => part.DataContext == row && part.IsEffectivelyVisible).ToList();

        // A row without effect says why, so it is shown too.
        parts.FirstOrDefault()?.BringIntoView();

        // The sign that sets it back stands before the control and is not what somebody has come for.
        parts.LastOrDefault(part => part is { Focusable: true, IsEffectivelyEnabled: true })?.Focus(NavigationMethod.Directional);
    }
}
