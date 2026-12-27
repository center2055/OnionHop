using System.Globalization;

namespace OnionHop.App.Languages;

/// <summary>Percent, sizes and times, as the language writes them.</summary>
internal static class Amounts
{
    private const char NoBreak = '\u00A0';
    private const double Thousand = 1000;

    public static string Percent(this Language language, int percent) => language.Number(percent) + language.Code switch
    {
        "de" or "fr" or "ru" => $"{NoBreak}%",
        "fa" or "ckb" or "azb" => "٪",
        _ => "%",
    };

    /// <summary>Counted in thousands, as the providers do it.</summary>
    public static string Size(this Language language, long bytes)
    {
        var (kilo, mega, giga) = (bytes / Thousand, bytes / Thousand / Thousand, bytes / Thousand / Thousand / Thousand);
        var (amount, unit) = mega < 1 && bytes > 0 ? (Math.Floor(kilo), "kB") : giga < 1 ? (Shortened(mega), "MB") : (Shortened(giga), "GB");
        return language.Isolated($"{language.Number(amount)}{NoBreak}{unit}");
    }

    /// <summary>A pause has the unit of the few bytes before and after it, or the unit would change every second.</summary>
    public static string Speed(this Language language, long bytesInSecond) => language.Isolated($"{language.Size(Math.Max(bytesInSecond, 1))}/s");

    /// <summary>How long an answer took.</summary>
    public static string Milliseconds(this Language language, int time) => language.Isolated($"{language.Number(time)}{NoBreak}ms");

    /// <summary>Minutes and seconds.</summary>
    public static string Clock(this Language language, TimeSpan time)
    {
        var seconds = Math.Max(0, (int)time.TotalSeconds);
        return $"{language.Number(seconds / 60)}:{language.Number(seconds % 60 / 10)}{language.Number(seconds % 10)}";
    }

    /// <summary>Hours and minutes of a day with 24 hours.</summary>
    public static string TimeOfDay(this Language language, DateTimeOffset time) => language.Clock(TimeSpan.FromSeconds((time.Hour * 60) + time.Minute));

    /// <summary>How long something has lasted, in its two largest units.</summary>
    public static string Lasts(this Texts texts, TimeSpan time) => time switch
    {
        { TotalHours: < 1 } => texts.Say("session.minutes", Math.Max(0, time.Minutes)),
        { TotalDays: < 1 } => texts.Say("session.hours", time.Hours, time.Minutes),
        _ => texts.Say("session.days", time.Days, time.Hours),
    };

    private static string Number(this Language language, double amount)
    {
        var parts = amount.ToString(CultureInfo.InvariantCulture).Split('.');
        var whole = language.Number(int.Parse(parts[0], CultureInfo.InvariantCulture));
        if (parts.Length == 1) return whole;
        var sign = language.Code switch { "en" or "zh" => '.', "fa" or "ckb" or "azb" => '٫', _ => ',' };
        return $"{whole}{sign}{language.Number(int.Parse(parts[1], CultureInfo.InvariantCulture))}";
    }

    /// <summary>Three digits at most, and never more than there is.</summary>
    private static double Shortened(double amount) => amount < 100 ? Math.Floor(amount * 10) / 10 : Math.Floor(amount);
}
