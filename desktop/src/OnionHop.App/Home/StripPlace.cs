using CommunityToolkit.Mvvm.ComponentModel;

namespace OnionHop.App.Home;

/// <summary>
/// One place in the row at the foot of the card. It stays while its amount changes every second, because a screen reader
/// loses a text that is made anew.
/// </summary>
internal sealed class StripPlace(StripCell cell) : ObservableObject
{
    public StripCell Cell { get; set => SetProperty(ref field, value); } = cell;
}
