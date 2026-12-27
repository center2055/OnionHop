using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace OnionHop.App.Controls;

internal static class EditMenu
{
    /// <summary>Only what is marked. It must never empty the whole field by surprise.</summary>
    public static ICommand DeleteCommand { get; } = new RelayCommand<TextBox>(box =>
    {
        if (box is { IsReadOnly: false } && box.SelectionStart != box.SelectionEnd) box.SelectedText = "";
    });
}
