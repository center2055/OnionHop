using System.Globalization;

namespace OnionHop.App.Languages;

/// <summary>One of the languages of the app.</summary>
/// <param name="Code">As in the setting and in the name of the file.</param>
/// <param name="OwnName">For the list to choose from, so that everybody finds their own.</param>
/// <param name="IsRightToLeft">The whole window is mirrored then.</param>
/// <param name="Digits">From 0 to 9.</param>
internal sealed record Language(string Code, string OwnName, bool IsRightToLeft = false, string Digits = Language.WesternDigits)
{
    private const string WesternDigits = "0123456789";
    private const string PersianDigits = "۰۱۲۳۴۵۶۷۸۹";

    public static Language English { get; } = new("en", "English");

    /// <summary>In the order of 3.x.</summary>
    public static IReadOnlyList<Language> All { get; } =
    [
        English,
        new("de", "Deutsch"),
        new("fr", "Français"),
        new("ru", "Русский"),
        new("zh", "简体中文"),
        new("fa", "فارسی", IsRightToLeft: true, PersianDigits),
        new("ckb", "کوردیی ناوەندی", IsRightToLeft: true, "٠١٢٣٤٥٦٧٨٩"),
        new("azb", "تۆرکجه", IsRightToLeft: true, PersianDigits),
    ];

    /// <summary>How the language sorts names, large and small letters together.</summary>
    public IComparer<string> Order => StringComparer.Create(CultureInfo.GetCultureInfo(Code), CompareOptions.IgnoreCase);

    /// <param name="setting">Null: the language of the system, or English if the app does not have it.</param>
    /// <param name="system">The language of the system.</param>
    public static Language Of(string? setting, CultureInfo system) =>
        All.FirstOrDefault(language => language.Code == (setting ?? CodeOf(system))) ?? English;

    public string Number(int number) =>
        string.Concat(number.ToString(CultureInfo.InvariantCulture).Select(sign => char.IsAsciiDigit(sign) ? Digits[sign - '0'] : sign));

    /// <summary>
    /// Names and addresses in Latin letters stay as they are between words that are read from right to left. Otherwise the
    /// signs at their ends jump to the other side.
    /// </summary>
    public string Isolated(string text) => IsRightToLeft ? $"\u2068{text}\u2069" : text;

    /// <summary>The form of a word beside a number, by the rules of Unicode. A form that a text does not have is "many".</summary>
    public string FormFor(int number) => Code switch
    {
        "zh" => "many",
        "fr" or "fa" => number is 0 or 1 ? "one" : "many",
        "ru" => (number % 10, number % 100) switch
        {
            (1, not 11) => "one",
            (2 or 3 or 4, not (12 or 13 or 14)) => "few",
            _ => "many",
        },
        _ => number == 1 ? "one" : "many",
    };

    /// <summary>Kurdish and Azerbaijani are also written in Latin letters. Whoever does that reads English more easily than these.</summary>
    private static string CodeOf(CultureInfo system) => system.Name.ToLowerInvariant() switch
    {
        var name when name.StartsWith("ku-arab", StringComparison.Ordinal) => "ckb",
        var name when name.StartsWith("az-arab", StringComparison.Ordinal) => "azb",
        var name => name.Split('-')[0],
    };
}
