using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Start;
using OnionHop.Core.Log;

namespace OnionHop.App.Tests.Start;

public sealed class ReportTests
{
    private const string Home = "/home/jane";
    private static readonly DateTimeOffset When = new(2026, 10, 3, 14, 5, 6, TimeSpan.Zero);

    /// <summary>#81 and #98: people post it in public.</summary>
    [Fact]
    public void The_report_about_a_crash_says_what_happened_and_nothing_about_the_user()
    {
        var redactor = new Redactor(Home);
        var lines = new RecentLines(redactor, new FakeTimeProvider(When));
        lines.Add("Tries obfs4 192.0.2.7:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=c2VjcmV0");
        lines.Add($"Reads {Home}/.config/onionhop/settings.json");

        var report = CrashReport.Of(Thrown(), When, lines.All(), redactor);

        Assert.Contains("OnionHop 3.99.0", report);
        Assert.Contains("InvalidOperationException", report);
        Assert.Contains("ReportTests", report);
        Assert.Contains("Tries obfs4", report);
        Assert.DoesNotContain("192.0.2", report);
        Assert.DoesNotContain("c2VjcmV0", report);
        Assert.DoesNotContain("jane", report);
    }

    /// <summary>3.8.3: on a Persian computer the year was 1405.</summary>
    [Theory]
    [InlineData("fa-IR")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    public void Dates_are_the_same_on_every_computer(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var lines = new RecentLines(new Redactor(null), new FakeTimeProvider(When));
            lines.Add("Starts");

            Assert.Equal(["2026-10-03 14:05:06 Starts"], lines.All());
            Assert.Contains("2026-10-03 14:05:06 UTC", CrashReport.Of(Thrown(), When, [], new Redactor(null)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Only_the_last_lines_are_kept()
    {
        var lines = new RecentLines(new Redactor(null), new FakeTimeProvider(When));

        for (var i = 1; i <= 500; i++) lines.Add($"Line {i}");

        Assert.Equal(200, lines.All().Count);
        Assert.EndsWith("Line 500", lines.All()[^1]);
    }

    [Fact]
    public void Where_nothing_can_be_written_the_end_still_goes_on()
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-crash-");
        try
        {
            CrashReport.Save(Path.Combine(folder.FullName, "new"), "one");
            Assert.Equal("one", File.ReadAllText(Path.Combine(folder.FullName, "new", "crash-report.txt")));

            File.WriteAllText(Path.Combine(folder.FullName, "file"), "");
            CrashReport.Save(Path.Combine(folder.FullName, "file"), "two");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static InvalidOperationException Thrown()
    {
        try
        {
            throw new InvalidOperationException($"Could not open {Home}/bridges.txt");
        }
        catch (InvalidOperationException error)
        {
            return error;
        }
    }
}
