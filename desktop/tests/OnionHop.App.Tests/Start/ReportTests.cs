using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Start;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Connecting;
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

    /// <summary>An unusual computer makes itself felt while the files are opened, when there is nothing to undo and not even a folder.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_crash_is_written_down_from_the_first_moment_and_after_everything_is_undone(bool isConnected)
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-crash-");
        try
        {
            var report = Path.Combine(folder.FullName, "new", "crash-report.txt");
            var watch = new CrashWatch(Path.Combine(folder.FullName, "new"), new Redactor(Home), new FakeTimeProvider(When));
            watch.Lines.Add("Starts");
            if (isConnected) watch.Ending = new Ending(Undo, () => ValueTask.CompletedTask, new FakeTimeProvider(When), watch.Lines.Add);

            watch.Take(Thrown());

            var text = File.ReadAllText(report);
            Assert.Contains("InvalidOperationException", text);
            Assert.Contains("Starts", text);
            Assert.DoesNotContain("jane", text);
            Assert.Equal(isConnected, text.Contains("Undone before the report: True"));

            ValueTask Undo()
            {
                watch.Lines.Add($"Undone before the report: {!File.Exists(report)}");
                return ValueTask.CompletedTask;
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>The button "Copy report". It says where it broke and names no relay, no address and no bridge (#81, #98).</summary>
    [Fact]
    public void The_report_about_a_failure_says_where_it_broke_and_nothing_about_the_way()
    {
        var why = new Reason(ReasonCode.DownloadStalled, "192.0.2.7:443 0123456789ABCDEF0123456789ABCDEF01234567");
        var tries = new[] { Homes.Try(Way.Direct, AttemptResult.Failed, 5, ReasonCode.NothingAnswered), Homes.Try(Homes.Snowflake, AttemptResult.Failed, 48) with { Reason = why } };
        var failed = Homes.In(new ConnectionState.Failed(FailureReport.Of(why))) with { Attempts = [.. tries], Route = Homes.WithBridge };

        var report = StateReport.Of(failed, When, ["2026-10-03 14:05:06 Starts"]);

        Assert.Equal(["Failed: DownloadStalled at FirstHop", "Direct: Failed at 5% NothingAnswered", "Snowflake: Failed at 48% DownloadStalled", "", "2026-10-03 14:05:06 Starts", ""], report.Split('\n')[^6..]);
        Assert.StartsWith("OnionHop 3.99.0", report, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2", report);
        Assert.DoesNotContain("0123456789", report);
        Assert.DoesNotContain("kestrel", report);
        Assert.Contains("\nConnected\n", StateReport.Of(Homes.Connected(), When, []));
    }

    /// <summary>
    /// Through Tor even the name of the server is asked by Tor. Without it no proxy of the system stands in between, and nobody
    /// is led on to another address.
    /// </summary>
    [Fact]
    public void Our_own_questions_go_through_Tor_or_nowhere_else()
    {
        using var tor = (SocketsHttpHandler)TorWeb.Open(9150);
        using var plain = (SocketsHttpHandler)TorWeb.Open(null);

        Assert.Equal((true, new Uri("socks5://127.0.0.1:9150")), (tor.UseProxy, tor.Proxy!.GetProxy(new Uri("https://example.com/"))));
        Assert.False(tor.Proxy.IsBypassed(new Uri("https://localhost/")));
        Assert.Equal((false, null), (plain.UseProxy, plain.Proxy));
        Assert.All([tor, plain], web => Assert.Equal((false, false), (web.AllowAutoRedirect, web.UseCookies)));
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
