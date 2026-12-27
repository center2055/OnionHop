using CommunityToolkit.Mvvm.Input;

namespace OnionHop.App.Home;

/// <summary>A page that a <see cref="HomeSheet"/> can take the place of: Home and the settings.</summary>
internal interface ISheetPage
{
    /// <summary>Null: the page is there.</summary>
    HomeSheet? Sheet { get; }

    IRelayCommand CloseSheetCommand { get; }

    /// <summary>A button of the sheet.</summary>
    IAsyncRelayCommand<HomeButton> DoCommand { get; }

    /// <summary>One of its values.</summary>
    IAsyncRelayCommand<string> CopyCommand { get; }
}
