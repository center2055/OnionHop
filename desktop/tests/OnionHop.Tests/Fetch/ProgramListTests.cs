using System.Text.RegularExpressions;
using OnionHop.Fetch;

namespace OnionHop.Tests.Fetch;

/// <summary>Reads the real versions.json.</summary>
public sealed partial class ProgramListTests
{
    private static readonly ProgramList List = ProgramList.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "versions.json")));

    public static TheoryData<string> Systems => [.. List.Systems];

    [Fact]
    public void All_systems_with_a_package_are_in_the_list() =>
        Assert.Equal(["win-x64", "linux-x64", "linux-arm64", "linux-arm", "osx-x64", "osx-arm64"], List.Systems);

    /// <summary>
    /// A missing program or a name without its ending was found only by users (#42, #65, #89, #95). WebTunnel has no
    /// program of its own, lyrebird does it (#88).
    /// </summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public void Every_system_gets_all_programs_under_the_right_name(string system)
    {
        var ending = system.StartsWith("win", StringComparison.Ordinal) ? ".exe" : "";
        string[] programs =
        [
            "artihop/artihop", "tor/pluggable_transports/dnstt-client", "tor/pluggable_transports/lyrebird",
            "tor/tor", "vpn/sing-box",
        ];
        var archived = List.DownloadsFor(system).SelectMany(d => d.Files).Where(f => f.Executable).Select(f => f.To);
        var built = List.BuildsFor(system).SelectMany(b => b.Target.Files).Where(f => !IsLicence(f));

        Assert.Equal(programs.Select(p => p + ending), archived.Concat(built).Order(StringComparer.Ordinal));
        Assert.Superset(new HashSet<string> { "tor/geoip", "tor/geoip6" }, TargetsOf(system).ToHashSet());
    }

    /// <summary>A Raspberry Pi once got programs for a PC (#89), and 64 bit ARM has packages of its own (#95).</summary>
    [Theory]
    [InlineData("win-x64", "windows-(x86_64|amd64)|GOOS=windows GOARCH=amd64 |--target x86_64-pc-windows-msvc$")]
    [InlineData("linux-x64", "linux-(x86_64|amd64)|GOOS=linux GOARCH=amd64 |--target x86_64-unknown-linux-gnu$")]
    [InlineData("linux-arm64", "linux-(aarch64|arm64)|GOOS=linux GOARCH=arm64 |--target aarch64-unknown-linux-gnu$")]
    [InlineData("linux-arm", "linux-armv7|GOOS=linux GOARCH=arm GOARM=7 |--target armv7-unknown-linux-gnueabihf$|^arm-linux-gnueabihf-strip ")]
    [InlineData("osx-x64", "(macos-x86_64|darwin-amd64)|GOOS=darwin GOARCH=amd64 |--target x86_64-apple-darwin$")]
    [InlineData("osx-arm64", "(macos-aarch64|darwin-arm64)|GOOS=darwin GOARCH=arm64 |--target aarch64-apple-darwin$")]
    public void Every_program_is_for_the_processor_of_its_system(string system, string itsNames)
    {
        // The archive for 32 bit ARM without a program in it only brings the location database.
        var addresses = List.DownloadsFor(system).Where(d => d.Files.Any(f => f.Executable)).SelectMany(d => d.Addresses);
        Assert.All(addresses, a => Assert.Matches(itsNames, a));
        Assert.All(List.BuildsFor(system), b => Assert.Contains(b.Target.Commands, c => Regex.IsMatch(c, itsNames)));
    }

    /// <summary>The packages of one release once had different versions of sing-box (fixed in 3.10).</summary>
    [Fact]
    public void All_systems_get_the_same_version_of_a_program()
    {
        var folders = List.Downloads.SelectMany(d => d.Addresses).Select(a => new Uri(a)).ToLookup(a => a.Host, a => a.AbsolutePath[..a.AbsolutePath.LastIndexOf('/')]);
        Assert.All(folders, host => Assert.Single(host.Distinct()));

        // The bundle of the Tor Project has a number of its own, the one of Tor Browser.
        var archives = List.Downloads.SelectMany(d => d.Addresses).Where(a => !a.Contains("tor-expert-bundle", StringComparison.Ordinal))
            .Concat(List.Builds.SelectMany(b => b.Sources).Where(s => s.Sha256 is not null).Select(s => s.Address)).Select(a => Path.GetFileName(a)!);
        Assert.All(archives, file => Assert.Contains(List.Programs, p => file.StartsWith($"{p.Name}-{p.Version}", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public void No_two_files_have_the_same_target(string system) =>
        Assert.Distinct(TargetsOf(system), StringComparer.OrdinalIgnoreCase);

    [Theory]
    [MemberData(nameof(Systems))]
    public void Every_program_brings_its_licence(string system)
    {
        // The location database names its licence in its first lines.
        var archived = List.DownloadsFor(system).SelectMany(d => d.Files).ToLookup(f => f.Program, f => f.To);
        var missing = archived.Where(p => p.Key != "IPFire location database" && !p.Any(IsLicence)).Select(p => p.Key);
        Assert.Empty(missing);

        foreach (var (build, target) in List.BuildsFor(system))
        {
            Assert.True(target.Files.Any(IsLicence) || archived[build.Program].Any(IsLicence), build.Program);
        }
    }

    [Fact]
    public void Every_program_is_described_once_and_used()
    {
        var used = List.Downloads.SelectMany(d => d.Files).Select(f => f.Program).Concat(List.Builds.Select(b => b.Program));
        Assert.Equal(List.Programs.Select(p => p.Name).Order(StringComparer.Ordinal), used.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Everything_comes_over_https_and_is_pinned()
    {
        var addresses = List.Downloads.SelectMany(d => d.Addresses).Concat(List.Builds.SelectMany(b => b.Sources).Select(s => s.Address))
            .Concat(List.Programs.SelectMany(p => new[] { p.LicenceAddress, p.Source }));
        Assert.All(addresses, a => Assert.StartsWith("https://", a, StringComparison.Ordinal));
        Assert.All(List.Downloads, d => Assert.Matches(Checksum(), d.Sha256));
        foreach (var source in List.Builds.SelectMany(b => b.Sources))
        {
            Assert.True(source.Sha256 is null ? Commit().IsMatch(source.Commit ?? "") : source.Commit is null && Checksum().IsMatch(source.Sha256), source.Address);
        }
    }

    [Fact]
    public void Only_the_command_line_is_offered_for_32_bit_ARM()
    {
        var packages = List.Downloads.Select(d => (d.System, d.Packages)).Concat(List.Builds.SelectMany(b => b.Targets).Select(t => (t.System, t.Packages)));
        Assert.All(packages, p => Assert.Equal(p.System == "linux-arm" ? ["cli"] : ["app", "cli"], p.Packages));
    }

    /// <summary>Otherwise a build ends without an error and its package lacks a program.</summary>
    [Fact]
    public void The_commands_of_a_build_name_every_file_it_has_to_make()
    {
        foreach (var target in List.Builds.SelectMany(b => b.Targets))
        {
            var commands = string.Join('\n', target.Commands);
            Assert.All(target.Files, file => Assert.True(
                commands.Contains($"{{folder}}/{file}", StringComparison.Ordinal) ||
                commands.Contains($"/{Path.GetFileName(file)} {{folder}}/{Path.GetDirectoryName(file)}/", StringComparison.Ordinal), file));
        }
    }

    [Theory]
    [InlineData("""{ "programs": [], "downloads": [], "builds": [], "download": [] }""")]
    [InlineData("""{ "programs": [], "downloads": [] }""")]
    [InlineData("""{ "programs": [], "downloads": [], "builds": [], "builds": [] }""")]
    [InlineData("null")]
    [InlineData("{")]
    public void A_mistake_in_the_list_is_an_error(string json) => Assert.Throws<FetchException>(() => ProgramList.Parse(json));

    [Fact]
    public void An_unknown_system_is_an_error() => Assert.Throws<FetchException>(() => List.DownloadsFor("win-arm64"));

    private static IEnumerable<string> TargetsOf(string system) =>
        List.DownloadsFor(system).SelectMany(d => d.Files).Select(f => f.To).Concat(List.BuildsFor(system).SelectMany(b => b.Target.Files));

    private static bool IsLicence(string file) => file.StartsWith("licences/", StringComparison.Ordinal);

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Checksum();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex Commit();
}
