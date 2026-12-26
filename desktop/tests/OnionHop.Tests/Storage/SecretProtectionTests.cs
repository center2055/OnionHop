using System.Security.Cryptography;
using System.Text;
using OnionHop.Platform;

namespace OnionHop.Tests.Storage;

public sealed class SecretProtectionTests
{
    [Fact]
    public void Windows_opens_what_3_x_has_encrypted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows encrypts for a user.");
        if (!OperatingSystem.IsWindows()) return;

        // The way of 3.x, on this computer, because another one could not open it.
        var stored = "dpapi:v1:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes("sécret word"), null, DataProtectionScope.CurrentUser));
        var protection = new SecretProtection();

        Assert.Equal("sécret word", protection.Unprotect(stored));
        var ours = protection.Protect("sécret word")!;
        Assert.StartsWith("dpapi:v1:", ours, StringComparison.Ordinal);
        Assert.DoesNotContain("word", ours, StringComparison.Ordinal);
        Assert.Equal("sécret word", protection.Unprotect(ours));
    }

    [Theory]
    [InlineData("dpapi:v1:")]
    [InlineData("dpapi:v1:not base64!")]
    [InlineData("dpapi:v1:AAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void A_damaged_one_gives_nothing_on_every_system(string stored) => Assert.Null(new SecretProtection().Unprotect(stored));

    [Fact]
    public void A_plain_one_from_an_old_file_stays_as_it_is() => Assert.Equal("secret word", new SecretProtection().Unprotect("secret word"));

    [Fact]
    public void Linux_and_macOS_leave_it_to_the_rights_of_the_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows encrypts it.");
        Assert.Equal("secret word", new SecretProtection().Protect("secret word"));
    }

    [Fact]
    public void Previews_have_a_settings_folder_of_their_own()
    {
        Assert.EndsWith("OnionHop", SettingsFolder.Of(preview: false), StringComparison.Ordinal);
        Assert.EndsWith("OnionHop-preview", SettingsFolder.Of(preview: true), StringComparison.Ordinal);
        Assert.True(Path.IsPathFullyQualified(SettingsFolder.Of(preview: true)));
    }
}
