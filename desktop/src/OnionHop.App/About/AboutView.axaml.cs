using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace OnionHop.App.About;

/// <summary>Draws the page. What opens on it starts at its top, wherever the page before was scrolled to.</summary>
internal sealed partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => (DataContext as INotifyPropertyChanged)?.PropertyChanged += OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AboutViewModel.Sheet)) this.FindAncestorOfType<ScrollViewer>()?.Offset = default(Vector);
    }
}
