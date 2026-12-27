using OnionHop.App.Controls;

namespace OnionHop.App.Tests.Controls;

/// <summary>Examples of what stands in the controls. Long ones, because those break a page first (3.8.4).</summary>
internal sealed record Words(
    IReadOnlyList<string> Stops,
    IReadOnlyList<string> Values,
    IReadOnlyList<string> Tips,
    string Direct,
    string Hidden,
    string HiddenValue,
    string Heading,
    IReadOnlyList<string> Rows,
    IReadOnlyList<string> Hints,
    string WhyNot,
    IReadOnlyList<Choice> Choices,
    IReadOnlyList<string> Buttons,
    string Search,
    string Empty)
{
    public static Words In(string language) => language switch
    {
        "de" => German,
        "fa" => Persian,
        _ => English,
    };

    private static Words English { get; } = new(
        ["You", "Entry", "Middle", "Exit", "Internet"],
        ["This computer", "Bridge", "Germany", "Netherlands", "See the exit relay, not you"],
        ["Where you are", "The first relay", "The second relay", "The last relay", "The sites you open"],
        "Everything else goes direct",
        "Relays",
        "ArtiHop chooses them",
        "General",
        ["Connect when OnionHop starts", "Close to tray", "Block everything without Tor", "Language", "Port", "Exit country", "Address"],
        ["You are asked nothing.", "Sites that you open see this country instead of yours."],
        "Only counts for the whole computer.",
        [new Choice(1, "Automatic", "OnionHop finds the way that works here."), new Choice(2, "Without a bridge", "Fast, but everybody sees that you use Tor.", "12"), new Choice(3, "Snowflake")],
        ["Save", "Try with bridges", "Cancel", "What is a bridge?"],
        "Search for a country",
        "Nothing has been written down yet.");

    private static Words German { get; } = new(
        ["Du", "Eingang", "Mitte", "Ausgang", "Internet"],
        ["Dieser Computer", "Brücke", "Deutschland", "Vereinigte Staaten", "Sehen das Ausgangsrelay, nicht dich"],
        ["Hier bist du", "Das erste Relay", "Das zweite Relay", "Das letzte Relay", "Die Seiten, die du öffnest"],
        "Alles andere geht direkt ins Internet",
        "Relays",
        "ArtiHop wählt sie aus",
        "Allgemeines",
        ["Beim Start von OnionHop verbinden", "Beim Schließen in den Infobereich", "Alles sperren, was nicht durch Tor geht", "Sprache", "Port", "Ausgangsland", "Adresse"],
        ["Du wirst nicht gefragt.", "Seiten, die du öffnest, sehen dieses Land statt deinem."],
        "Zählt nur für den ganzen Computer.",
        [new Choice(1, "Automatisch", "OnionHop findet den Weg, der hier funktioniert."), new Choice(2, "Ohne Brücke", "Schnell, aber alle sehen, dass du Tor benutzt.", "12"), new Choice(3, "Snowflake")],
        ["Speichern", "Mit Brücken versuchen", "Abbrechen", "Was ist eine Brücke?"],
        "Nach einem Land suchen",
        "Bisher wurde nichts aufgeschrieben.");

    private static Words Persian { get; } = new(
        ["شما", "ورودی", "میانی", "خروجی", "اینترنت"],
        ["این رایانه", "پل", "آلمان", "هلند", "رله خروجی را می‌بینند، نه شما را"],
        ["شما اینجا هستید", "اولین رله", "دومین رله", "آخرین رله", "سایت‌هایی که باز می‌کنید"],
        "بقیه مستقیم می‌رود",
        "رله‌ها",
        "ArtiHop آن‌ها را انتخاب می‌کند",
        "عمومی",
        ["هنگام شروع OnionHop وصل شو", "بستن به سینی", "مسدود کردن همه چیز بدون Tor", "زبان", "درگاه", "کشور خروجی", "آدرس"],
        ["از شما چیزی پرسیده نمی‌شود.", "سایت‌ها این کشور را به جای کشور شما می‌بینند."],
        "فقط برای کل رایانه کاربرد دارد.",
        [new Choice(1, "خودکار", "OnionHop راهی را پیدا می‌کند که اینجا کار می‌کند."), new Choice(2, "بدون پل", "سریع است، اما همه می‌بینند که از Tor استفاده می‌کنید.", "۱۲"), new Choice(3, "Snowflake")],
        ["ذخیره", "امتحان با پل", "لغو", "پل چیست؟"],
        "جستجوی کشور",
        "هنوز چیزی نوشته نشده است.");
}
