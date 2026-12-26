using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace OnionHop.App.Controls;

/// <summary>A field to search with. Its placeholder says what for and is also its name.</summary>
internal sealed class SearchBox : TextBox
{
    /// <summary>Runs on Enter, to take the first hit: type three letters, press Enter.</summary>
    public static readonly StyledProperty<ICommand?> TakeFirstCommandProperty = AvaloniaProperty.Register<SearchBox, ICommand?>(nameof(TakeFirstCommand));

    public ICommand? TakeFirstCommand
    {
        get => GetValue(TakeFirstCommandProperty);
        set => SetValue(TakeFirstCommandProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SearchBox);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(Text) && TakeFirstCommand is { } take)
        {
            take.Execute(null);
            e.Handled = true;
        }
        else
        {
            base.OnKeyDown(e);
        }
    }
}
