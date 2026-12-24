using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core;
using OnionHopV3.Core.Tor;
using Xunit;

namespace OnionHopV3.Tests.Tor;

/// <summary>
/// People pick "Custom list" on purpose: only the bridges in it may be used, and since these are often
/// private and the log gets posted, a line that is refused must not be written there.
/// </summary>
public sealed class OwnBridgeListTests
{
    private const string Fingerprint = "A143C79FF77B4354E98907944F8B1966C30DBC58";
    private const string PublicBridge = "obfs4 192.0.2.99:443 74FAD13168806246602538555B5521A0383A1875 cert=public iat-mode=0";

    private static async Task<(IReadOnlyList<string> Lines, string? Message, string Log)> Load(string? ownList, string bridgeType = "obfs4")
    {
        var dir = Path.Combine(Path.GetTempPath(), "OnionHopTests", Guid.NewGuid().ToString("N"));
        try
        {
            // Every install has such a file, so a fallback to public bridges finds something here.
            var ptDir = Path.Combine(dir, "tor", "pluggable_transports");
            Directory.CreateDirectory(ptDir);
            File.WriteAllText(Path.Combine(ptDir, "bridges-obfs4.txt"), PublicBridge);

            var log = new List<string>();
            var manager = new TorBridgeManager(dir);
            var config = new PluggableTransportConfig
            {
                Bridges = new Dictionary<string, List<string>> { ["obfs4"] = [PublicBridge] }
            };
            var lines = await manager.GetBridgeLinesAsync(
                new OnionHopConnectOptions
                {
                    SelectedBridgeType = bridgeType,
                    BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
                    CustomBridges = ownList
                },
                config,
                log.Add,
                CancellationToken.None);
            return (lines, manager.BridgeValidationMessage, string.Join("\n", log));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  \n ")]
    [InlineData("# only a note")]
    [InlineData("obfs4 yourdomain:443 FINGERPRINT cert=... iat-mode=0")]
    [InlineData("1.2.3.4")]
    [InlineData("vanilla 8.8.8.8 " + Fingerprint)]
    [InlineData("8.8.8.8:99999 " + Fingerprint)]
    public async Task An_unusable_list_is_never_replaced_by_public_bridges(string? ownList)
    {
        foreach (var bridgeType in new[] { "obfs4", "custom", "automatic" })
        {
            var (lines, message, _) = await Load(ownList, bridgeType);

            Assert.Empty(lines);
            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.DoesNotContain("fallback", message);
        }
    }

    [Fact]
    public async Task One_bad_line_does_not_bring_public_bridges_in_either()
    {
        var own = $"obfs4 192.0.2.10:443 {Fingerprint} cert=abc iat-mode=0";

        var (lines, _, _) = await Load($"1.2.3.4\n{own}");

        Assert.Equal(own, Assert.Single(lines));
    }

    [Theory]
    [InlineData("203.0.113.15.443 " + Fingerprint)]
    [InlineData("203.0.113.15:443" + Fingerprint + " cert=SECRETCERT iat-mode=0")]
    [InlineData("203.0.113.15:99443 " + Fingerprint + " cert=SECRETCERT iat-mode=0")]
    [InlineData("203.0.113.15:443:" + Fingerprint)]
    [InlineData("obfs4203.0.113.15:443-" + Fingerprint + "-cert=SECRETCERT")]
    [InlineData("203.0.113.15:4x3 " + Fingerprint + " url=https://hidden.test/SECRETPATH ver=0.0.3")]
    public async Task A_refused_line_is_not_written_to_the_log(string line)
    {
        foreach (var bridgeType in new[] { "obfs4", "custom" })
        {
            var (_, _, log) = await Load(line, bridgeType);

            foreach (var secret in new[] { "203.0.113.15", Fingerprint, "SECRETCERT", "hidden.test", "SECRETPATH" })
            {
                Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
