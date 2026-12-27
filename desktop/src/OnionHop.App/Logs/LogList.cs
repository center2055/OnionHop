using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace OnionHop.App.Logs;

/// <summary>Follows the newest line as long as the user stands at the end. Whoever reads further up is left alone.</summary>
internal sealed class LogList : ListBox
{
    /// <summary>Of a line that fits into the width.</summary>
    private const double LineHeight = 28;

    private ScrollViewer? _scroll;
    private bool _follows = true;

    protected override Type StyleKeyOverride => typeof(LogList);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _scroll?.ScrollChanged -= OnScrollChanged;
        _scroll = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        _scroll?.ScrollChanged += OnScrollChanged;
    }

    protected override Size MeasureOverride(Size availableSize) => base.MeasureOverride(ForWholeLines(availableSize));

    protected override Size ArrangeOverride(Size finalSize)
    {
        base.ArrangeOverride(ForWholeLines(finalSize));
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // Another filter is another list, and there too the newest line is what matters.
        if (change.Property == ItemsSourceProperty) _follows = true;
        if (_follows && (change.Property == ItemsSourceProperty || change.Property == ItemCountProperty)) FollowLater();
    }

    /// <summary>With the newest line at the end no line is cut in two at the top.</summary>
    private static Size ForWholeLines(Size size) => size.WithHeight(Math.Max(1, Math.Floor(size.Height / LineHeight)) * LineHeight);

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        var isAtEnd = _scroll!.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height - 1;
        if (isAtEnd) _follows = true;

        // With another size of the window or of the lines the place moves by itself. Only without that it was the user.
        else if (e.OffsetDelta.Y < 0 && e.ViewportDelta.Y == 0 && e.ExtentDelta.Y == 0) _follows = false;
        else if (_follows) FollowLater();
    }

    /// <summary>After the layout, which does not know the new lines yet.</summary>
    private void FollowLater() => Dispatcher.UIThread.Post(
        () =>
        {
            if (_follows && ItemCount > 0) ScrollIntoView(ItemCount - 1);
        },
        DispatcherPriority.Loaded);
}
