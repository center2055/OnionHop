using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core;

namespace OnionHop.App.About;

/// <param name="Title">Where it leads.</param>
/// <param name="Value">Whose page it is. Null: the title says it.</param>
/// <param name="Website">Opens in the browser of the user.</param>
internal sealed record AboutLink(string Title, string? Value, Uri Website);

/// <summary>Where OnionHop can be found. A new address comes in here only after somebody has opened it (#100).</summary>
internal static class AboutLinks
{
    public static ImmutableArray<AboutLink> In(Texts texts) =>
    [
        new(texts["about.report"], "GitHub Issues", new Uri($"{Contracts.Releases.Repository}/issues")),
        new("Telegram", null, new Uri("https://t.me/centerhop")),
        new("Discord", null, new Uri("https://discord.gg/y3MVspPzKQ")),
        new(texts["about.support"], "Ko-Fi", new Uri("https://ko-fi.com/center2055")),
        new(texts["about.website"], null, new Uri("https://www.onionhop.de")),
    ];
}
