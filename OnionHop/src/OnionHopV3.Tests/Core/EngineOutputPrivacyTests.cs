using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// Tor and Arti name the bridge they have trouble with, fingerprint and all, and their output goes into
/// the log. The lines below follow the format strings in their sources.
/// </summary>
public sealed class EngineOutputPrivacyTests
{
    private const string Fingerprint = "A143C79FF77B4354E98907944F8B1966C30DBC58";

    [Theory]
    [InlineData("[warn] Problem bootstrapping. Stuck at 10% (conn_done): Connected to a relay. (DONE; DONE; count 3; recommendation warn; host " + Fingerprint + " at 192.0.2.10:443)", "192.0.2.10:443")]
    [InlineData("[warn] Proxy Client: unable to connect OR connection (handshaking (proxy)) with 192.0.2.10:443 ID=<none> RSA_ID=" + Fingerprint + " (\"general SOCKS server failure\")", "general SOCKS server failure")]
    [InlineData("[notice] new bridge descriptor 'Example' (fresh): $" + Fingerprint + "~Example [abc] at 192.0.2.10", "new bridge descriptor")]
    [InlineData("[warn] Error parsing Bridge address '" + Fingerprint + "x'", "Error parsing Bridge address")]
    [InlineData("error: Cannot parse \"cert=SECRETCERT\" as identity key (bad), or PT key=value", "as identity key")]
    [InlineData("error: Expected PT key=value parameter, found \"SECRETCERT\" (which lacks an equals sign)", "lacks an equals sign")]
    // A cert with a space in it, or without "cert=": OnionHop hands these lines on and Tor refuses them.
    [InlineData("[warn] '\"SECRETCERT\"' is not a k=v item.", "is not a k=v item")]
    [InlineData("[warn] '\"SECRETCERT=\"' is not a k=v value.", "is not a k=v value")]
    [InlineData("[warn] '\"=SECRETCERT\"' is not a valid k=v value.", "is not a valid k=v value")]
    [InlineData("[warn] 'SECRETCERT' is too short to be a k=v value.", "is too short to be a k=v value")]
    [InlineData("[warn] Transport name is not a C identifier (cert=SECRETCERT).", "Transport name is not a C identifier")]
    [InlineData("error: More than one identity of the same type specified, at \"$" + Fingerprint + "\"", "More than one identity")]
    public void What_the_engines_print_about_a_bridge_keeps_its_sense_but_not_the_secrets(string line, string kept)
    {
        foreach (var output in new[] { Feed(new TorService(_ => { }), line), Feed(new ArtiService(_ => { }), line), Feed(new ArtiHopService(_ => { }), line) })
        {
            Assert.DoesNotContain(Fingerprint, output);
            Assert.DoesNotContain("SECRETCERT", output);
            Assert.Contains(kept, output);
        }
    }

    [Theory]
    [InlineData("Bootstrapped 45% (requesting_descriptors): Asking for relay descriptors")]
    [InlineData("[warn] Could not bind to 127.0.0.1:9050: Address already in use. Is Tor already running?")]
    [InlineData("[err] Unable to open configuration file 'C:\\Tor\\torrc'.")]
    public void Other_output_stays_as_it_is(string line)
    {
        Assert.Equal(line, Feed(new TorService(_ => { }), line));
    }

    // Hands the line over the way the process does and returns what is kept for the log afterwards.
    private static string Feed(object service, string line)
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var data = (DataReceivedEventArgs)Activator.CreateInstance(typeof(DataReceivedEventArgs), Hidden, null, [line], null)!;
        service.GetType().GetMethod("HandleOutput", Hidden)!.Invoke(service, [service, data]);
        return (string)service.GetType().GetProperty("RecentOutput")!.GetValue(service)!;
    }
}
