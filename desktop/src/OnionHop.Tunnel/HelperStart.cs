using System.Globalization;

namespace OnionHop.Tunnel;

/// <summary>
/// The start line of the helper. The app has opened the pipe or socket before, and the helper connects to it. The code is
/// new at every start and proves to the app that the helper it started has connected. The number of the app's process
/// proves to the helper that nobody else has opened the pipe.
/// </summary>
public sealed record HelperStart(string Pipe, string Code, int App)
{
    private const int MaxLength = 200;

    public IReadOnlyList<string> Arguments => [Pipe, Code, App.ToString(CultureInfo.InvariantCulture)];

    /// <summary>Null: this is no start line.</summary>
    public static HelperStart? Parse(IReadOnlyList<string> arguments) =>
        arguments is [var pipe, var code, var app] && IsPlain(pipe) && IsPlain(code)
        && int.TryParse(app, NumberStyles.None, CultureInfo.InvariantCulture, out var process) && process > 0
            ? new HelperStart(pipe, code, process)
            : null;

    // Whoever knows the code can pass for the helper.
    public override string ToString() => $"{Pipe} of {App}";

    /// <summary>Such a text needs no quotes in a start line and cannot leave the folder of the pipes.</summary>
    private static bool IsPlain(string text) => text is { Length: > 0 and <= MaxLength } && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');
}
