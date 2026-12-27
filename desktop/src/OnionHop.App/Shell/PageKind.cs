using Avalonia.Media;
using OnionHop.App.Controls;

namespace OnionHop.App.Shell;

/// <summary>In the order of the menu, which is that of 3.x. Ctrl and the number open them.</summary>
internal enum PageKind
{
    Home,
    Settings,
    Relays,
    Bridges,
    Apps,
    Logs,
    About,
}

/// <summary>One page in the menu.</summary>
/// <param name="Page">Which one.</param>
/// <param name="Text">Its name.</param>
/// <param name="Sign">Stands before the name, and alone in the folded menu.</param>
/// <param name="Tip">The name, or a little more than it.</param>
internal sealed record PageChoice(PageKind Page, string Text, Geometry Sign, string Tip) : Choice(Page, Text);
