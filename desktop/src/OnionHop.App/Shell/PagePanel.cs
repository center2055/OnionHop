using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace OnionHop.App.Shell;

/// <summary>
/// The place for the pages. Most are as high as what is in them, and then the page scrolls. One with a long list fills the
/// window instead and scrolls the list. Otherwise what stands below the list would only be reached after thousands of lines.
/// </summary>
internal sealed class PagePanel : Panel
{
    /// <summary>Set for a page that fills the window. It never gets less than its own smallest height.</summary>
    public static readonly AttachedProperty<bool> FillsProperty = AvaloniaProperty.RegisterAttached<PagePanel, Control, bool>("Fills");

    private ScrollViewer? _window;

    static PagePanel() => AffectsParentMeasure<PagePanel>(FillsProperty);

    public static bool GetFills(Control page) => page.GetValue(FillsProperty);

    public static void SetFills(Control page, bool fills) => page.SetValue(FillsProperty, fills);

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = default(Size);
        foreach (var page in Children)
        {
            page.Measure(availableSize.WithHeight(HeightFor(page) ?? availableSize.Height));
            size = new Size(Math.Max(size.Width, page.DesiredSize.Width), Math.Max(size.Height, HeightFor(page) ?? page.DesiredSize.Height));
        }

        return size;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = this.FindAncestorOfType<ScrollViewer>();
        _window?.PropertyChanged += OnWindowChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window?.PropertyChanged -= OnWindowChanged;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Null: as high as it wants to be.</summary>
    private double? HeightFor(Control page) =>
        page.IsVisible && GetFills(page) && _window is { Viewport.Height: > 0 and var height } ? Math.Max(page.MinHeight, height - Margin.Top - Margin.Bottom) : null;

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == ScrollViewer.ViewportProperty) InvalidateMeasure();
    }
}
