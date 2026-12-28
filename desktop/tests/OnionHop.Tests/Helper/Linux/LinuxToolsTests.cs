using OnionHop.Helper.Linux;

namespace OnionHop.Tests.Helper.Linux;

public sealed class LinuxToolsTests
{
    /// <summary>
    /// Whoever kills all programs of OnionHop at once leaves the one that tells of changes in the firewall. The next helper
    /// ends it, and nothing of the user.
    /// </summary>
    [Theory]
    [InlineData("/usr/sbin/nft monitor", "", true)]
    [InlineData("/usr/sbin/nft list tables", "", false)]
    [InlineData("/usr/sbin/nft monitor trace", "", false)]
    [InlineData("/usr/sbin/ip monitor", "", false)]
    [InlineData("/usr/sbin/nft monitor", "HOME=/root", false)]
    [InlineData("", "", false)]
    public void Only_the_watcher_of_the_firewall_that_a_killed_helper_has_left_is_ended(string line, string more, bool isOurs)
    {
        var variables = LinuxTools.Variables.Select(variable => $"{variable.Key}={variable.Value}").Append(more);

        Assert.Equal(isOurs, LinuxTools.IsFollowed(AsLinuxTellsIt(line.Split(' ')), AsLinuxTellsIt(variables)));
    }

    /// <summary>Somebody who watches the firewall in a terminal has other variables, and a process that is just ending has none.</summary>
    [Theory]
    [InlineData("PATH=/usr/bin LC_ALL=C")]
    [InlineData("LC_ALL=C")]
    [InlineData("")]
    public void Whoever_watches_the_firewall_with_other_variables_goes_on(string variables) =>
        Assert.False(LinuxTools.IsFollowed("/usr/sbin/nft\0monitor\0", AsLinuxTellsIt(variables.Split(' '))));

    private static string AsLinuxTellsIt(IEnumerable<string> texts) => string.Concat(texts.Where(text => text.Length > 0).Select(text => text + '\0'));
}
