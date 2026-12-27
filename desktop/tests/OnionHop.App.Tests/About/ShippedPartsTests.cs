using System.Text.Json;
using OnionHop.App.About;

namespace OnionHop.App.Tests.About;

/// <summary>Every licence of what ships is on the page. A new program or package makes one of these tests fail until it is there too.</summary>
public sealed class ShippedPartsTests
{
    /// <summary>In which part a package of the app is named. One that is not in here is new.</summary>
    private static readonly IReadOnlyDictionary<string, string> PartOf = new Dictionary<string, string>
    {
        ["Avalonia"] = "Avalonia",
        ["Avalonia.Angle.Windows.Natives"] = "ANGLE",
        ["Avalonia.Desktop"] = "Avalonia",
        ["Avalonia.FreeDesktop"] = "Avalonia",
        ["Avalonia.FreeDesktop.AtSpi"] = "Avalonia",
        ["Avalonia.HarfBuzz"] = "Avalonia",
        ["Avalonia.Native"] = "Avalonia",
        ["Avalonia.Remote.Protocol"] = "Avalonia",
        ["Avalonia.Skia"] = "Avalonia",
        ["Avalonia.Themes.Fluent"] = "Avalonia",
        ["Avalonia.Win32"] = "Avalonia",
        ["Avalonia.X11"] = "Avalonia",
        ["CommunityToolkit.Mvvm"] = ".NET Community Toolkit",
        ["HarfBuzzSharp"] = "HarfBuzzSharp, HarfBuzz",
        ["HarfBuzzSharp.NativeAssets.Linux"] = "HarfBuzzSharp, HarfBuzz",
        ["HarfBuzzSharp.NativeAssets.macOS"] = "HarfBuzzSharp, HarfBuzz",
        ["HarfBuzzSharp.NativeAssets.Win32"] = "HarfBuzzSharp, HarfBuzz",
        ["MicroCom.Runtime"] = "MicroCom",
        ["SkiaSharp"] = "SkiaSharp, Skia",
        ["SkiaSharp.NativeAssets.Linux"] = "SkiaSharp, Skia",
        ["SkiaSharp.NativeAssets.macOS"] = "SkiaSharp, Skia",
        ["SkiaSharp.NativeAssets.Win32"] = "SkiaSharp, Skia",
        ["System.Security.Cryptography.ProtectedData"] = ".NET",
        ["Tmds.DBus.Protocol"] = "Tmds.DBus.Protocol",
    };

    /// <summary>What comes into the app in another way than as a package.</summary>
    private static readonly string[] NoPackages = [".NET", "Onest", "Vazirmatn", "Material Design Icons", "Unicode CLDR", "OnionHop-Bridges-Collector"];

    [Fact]
    public void Every_package_that_the_app_is_built_with_is_named()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OnionHopV3.deps.json")));
        var packages = file.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(library => library.Value.GetProperty("type").GetString() == "package")
            .Select(library => library.Name.Split('/')[0])
            .Order(StringComparer.Ordinal);

        Assert.Equal(PartOf.Keys.Order(StringComparer.Ordinal), packages);
        Assert.Equal(PartOf.Values.Concat(NoPackages).Distinct().Order(StringComparer.Ordinal), BuiltIn.Parts.Select(part => part.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("linux-arm64")]
    [InlineData("osx-x64")]
    [InlineData("osx-arm64")]
    public void Every_program_in_the_package_is_named_with_the_version_from_the_list(string system)
    {
        var parts = ShippedPrograms.Of(system);
        Assert.Equal(Packed(system).Order(StringComparer.Ordinal), parts.Select(part => part.Title).Order(StringComparer.Ordinal));
        Assert.All(parts, part => Assert.True(part.Licence.Length > 2 && part.Website!.Scheme == "https", part.Name));

        // Only this one comes without a text, and then the website has it.
        Assert.Equal(["IPFire location database"], parts.Where(part => part.File is null).Select(part => part.Name));
    }

    [Fact]
    public void The_computer_that_runs_this_is_in_the_list() => Assert.NotEmpty(ShippedPrograms.Of(ShippedPrograms.Here));

    /// <summary>The words that stand in each of them, so that no text is empty or belongs to something else.</summary>
    [Theory]
    [InlineData("OnionHop", "GNU GENERAL PUBLIC LICENSE")]
    [InlineData(".NET", "Copyright (c) .NET Foundation and Contributors", "License notice for")]
    [InlineData("Avalonia", "Copyright (c) AvaloniaUI", "Permission is hereby granted")]
    [InlineData("MicroCom", "Permission is hereby granted")]
    [InlineData("SkiaSharp, Skia", "Copyright (c) 2015-2016 Xamarin", "Skia", "libpng")]
    [InlineData("HarfBuzzSharp, HarfBuzz", "HarfBuzz", "Permission is hereby granted")]
    [InlineData("ANGLE", "The ANGLE Project Authors")]
    [InlineData("Tmds.DBus.Protocol", "Permission is hereby granted")]
    [InlineData(".NET Community Toolkit", ".NET Community Toolkit", "THIRD-PARTY SOFTWARE NOTICES")]
    [InlineData("Onest", "SIL OPEN FONT LICENSE")]
    [InlineData("Vazirmatn", "SIL OPEN FONT LICENSE")]
    [InlineData("Material Design Icons", "Apache License")]
    [InlineData("Unicode CLDR", "UNICODE LICENSE V3")]
    public void Its_text_is_inside_the_app(string name, params string[] words)
    {
        var text = BuiltIn.Parts.Append(BuiltIn.OnionHop).Single(part => part.Name == name).ReadText("nowhere")!;
        foreach (var word in words) Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_part_has_its_text_here_or_on_a_website() =>
        Assert.All(BuiltIn.Parts, part => Assert.True(part.ReadText("nowhere") is not null || part.Website is not null, part.Name));

    [Fact]
    public void The_text_of_a_program_comes_from_the_folder_of_OnionHop()
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-licences-");
        Directory.CreateDirectory(Path.Combine(folder.FullName, "licences"));
        File.WriteAllText(Path.Combine(folder.FullName, "licences", "tor.txt"), "The words of Tor");
        var tor = ShippedPrograms.Of("linux-x64").Single(part => part.Name == "Tor");
        Assert.Equal(("The words of Tor", null), (tor.ReadText(folder.FullName), tor.ReadText(Path.Combine(folder.FullName, "elsewhere"))));
        folder.Delete(recursive: true);
    }

    /// <summary>Read once more in another way than the app does it.</summary>
    private static IEnumerable<string> Packed(string system)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppSource.Desktop, "versions.json")));
        var root = file.RootElement;
        bool IsForUs(JsonElement entry) => entry.GetProperty("system").GetString() == system && entry.GetProperty("packages").EnumerateArray().Any(name => name.GetString() == "app");
        var downloaded = root.GetProperty("downloads").EnumerateArray().Where(IsForUs).SelectMany(download => download.GetProperty("files").EnumerateArray()).Select(packed => packed.GetProperty("program").GetString()!);
        var built = root.GetProperty("builds").EnumerateArray().Where(build => build.GetProperty("targets").EnumerateArray().Any(IsForUs)).Select(build => build.GetProperty("program").GetString()!);
        var names = downloaded.Concat(built).ToHashSet();
        return [.. root.GetProperty("programs").EnumerateArray().Where(program => names.Contains(program.GetProperty("name").GetString()!)).Select(program => $"{program.GetProperty("name").GetString()} {program.GetProperty("version").GetString()}")];
    }
}
