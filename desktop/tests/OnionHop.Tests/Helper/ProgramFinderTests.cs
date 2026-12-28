using OnionHop.Helper;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Helper;

/// <summary>A block needs files, but people choose files, folders, names and packages. The rules of the tunnel say who is meant.</summary>
public sealed class ProgramFinderTests
{
    private const string Package = "Some.Video-App_0123456789abc";
    private const string PackageFolder = @"C:\Program Files\WindowsApps\Some.Video-App_1.2.0.0_x64__0123456789abc";

    private readonly FakePrograms _programs = new();

    [Fact]
    public void Programs_are_found_by_every_kind_of_choice()
    {
        _programs.Folders[@"C:\Chat"] = [@"C:\Chat\1.0\chat.exe"];
        _programs.Folders[Package] = [$@"{PackageFolder}\video.exe"];
        _programs.Runs.AddRange([@"C:\Chat\1.1\chat.exe", @"D:\Games\game.exe", @"C:\Windows\explorer.exe"]);

        Assert.Equal(
            [@"c:\chat\1.0\chat.exe", @"c:\chat\1.1\chat.exe", $@"{PackageFolder}\video.exe".ToLowerInvariant(), @"c:\tools\mail.exe", @"d:\games\game.exe"],
            Find(Tor(MatchKind.ExactPath, @"C:\Tools\mail.exe"), Tor(MatchKind.AppFolder, @"C:\Chat"), Tor(MatchKind.StorePackage, Package), Tor(MatchKind.Name, "GAME.EXE")));
    }

    /// <summary>What may go directly is not blocked, and a program without internet stays without it when it ties itself to an adapter.</summary>
    [Fact]
    public void The_more_exact_choice_counts_and_blocked_programs_belong_to_the_block()
    {
        _programs.Folders[@"C:\Chat"] = [@"C:\Chat\chat.exe", @"C:\Chat\updater.exe"];

        Assert.Equal(
            [@"c:\chat\chat.exe", @"c:\tools\spy.exe"],
            Find(
                Tor(MatchKind.AppFolder, @"C:\Chat"),
                new(new(MatchKind.ExactPath, @"C:\Chat\updater.exe"), TrafficPath.Direct, null),
                new(new(MatchKind.ExactPath, @"C:\Tools\spy.exe"), TrafficPath.Blocked, null)));
    }

    [Fact]
    public void A_path_can_be_written_with_the_other_slash() => Assert.Equal([@"c:\tools\mail.exe"], Find(Tor(MatchKind.ExactPath, "C:/Tools/mail.exe")));

    /// <summary>Windows starts some programs by the short form of their path, and they are not to be missed (#96).</summary>
    [Fact]
    public void Both_names_of_a_program_are_blocked()
    {
        _programs.OtherNames[@"C:\Program Files\Mail\mail.exe"] = @"c:\progra~1\mail\mail.exe";

        Assert.Equal([@"c:\program files\mail\mail.exe", @"c:\progra~1\mail\mail.exe"], Find(Tor(MatchKind.ExactPath, @"C:\Program Files\Mail\mail.exe")));
    }

    /// <summary>Somebody has removed it. The others are blocked all the same.</summary>
    [Fact]
    public void A_program_that_is_gone_does_not_stop_the_block()
    {
        _programs.Gone.Add(@"C:\Tools\old.exe");

        Assert.Equal([@"c:\tools\mail.exe"], Find(Tor(MatchKind.ExactPath, @"C:\Tools\old.exe"), Tor(MatchKind.ExactPath, @"C:\Tools\mail.exe")));
    }

    private static AppRoute Tor(MatchKind kind, string value) => new(new(kind, value), TrafficPath.Tor, null);

    private string[] Find(params AppRoute[] apps)
    {
        var plan = TunnelCases.SomeApps(TunnelSystem.Windows) with { Apps = [.. apps] };
        return new ProgramFinder(_programs, PreparedTunnel.Of(plan, "", new FakeComputer()), TunnelSystem.Windows).FindAll().Programs;
    }
}
