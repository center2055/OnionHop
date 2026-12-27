using Avalonia.Media;
using OnionHop.Core;

namespace OnionHop.App.Look;

/// <summary>
/// Both fonts are in the program, so it looks the same everywhere. Signs that neither has come from the fonts of the
/// system. There is one file for each weight, because Avalonia draws only the first weight of a file that holds them all.
/// </summary>
internal static class AppFonts
{
    private const string Folder = $"avares://{Contracts.Programs.App}/Assets/Fonts";

    public static FontFamily For(bool isRightToLeft) =>
        new(isRightToLeft ? $"{Folder}#Vazirmatn, {Folder}#Onest" : $"{Folder}#Onest, {Folder}#Vazirmatn");
}
