using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Platform.Windows;

namespace OnionHop.Platform;

/// <summary>
/// The languages that this computer is set to, for a guess at the country. The system itself is asked, because .NET knows
/// none in the command line, which also runs where libicu is missing (#89).
/// </summary>
internal static class SystemLanguages
{
    /// <summary>A window on macOS has no such variables, but .NET finds the language there.</summary>
    public static ImmutableArray<string> Read() => OperatingSystem.IsWindows()
        ? WindowsLanguages.Read()
        : Of([Environment.GetEnvironmentVariable("LC_ALL"), Environment.GetEnvironmentVariable("LANG"), CultureInfo.CurrentCulture.Name]);

    /// <param name="values">Such as fa_IR.UTF-8 or de_AT@euro. All count, because a script often sets one of them to C.</param>
    internal static ImmutableArray<string> Of(IEnumerable<string?> values) =>
        [.. values.OfType<string>().Select(value => value.Split('.', '@')[0]).Where(name => name.Length > 0).Distinct()];
}
