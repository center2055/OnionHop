using System.Runtime.Versioning;
using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Platform.Linux;

namespace OnionHop.Tests.Platform;

/// <summary>A small Linux in a folder. Its links are real ones.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxMenuTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("onionhop-menu-");

    public LinuxMenuTests() => Assert.SkipUnless(OperatingSystem.IsLinux(), "Links and paths of Linux.");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void Each_entry_leads_to_the_program_that_will_really_run()
    {
        Program("usr/lib/firefox/firefox");
        Text("usr/bin/firefox", "#!/bin/sh\nexport MOZ=1\nexec /usr/lib/firefox/firefox \"$@\"\n");
        Entry("firefox", "Firefox", "/usr/bin/firefox %u");
        Program("opt/google/chrome/chrome");
        Text("opt/google/chrome/google-chrome", "#!/bin/bash\nexec \"$HERE/chrome\" \"$@\"\n");
        Link("usr/bin/google-chrome-stable", "/opt/google/chrome/google-chrome");
        Entry("chrome", "Google Chrome", "/usr/bin/google-chrome-stable %U");
        Program("usr/bin/transmission-gtk");
        Entry("transmission", "Transmission", "env GTK=1 transmission-gtk %U");

        Assert.Equal(
            ["Firefox /usr/lib/firefox/firefox", "Google Chrome /opt/google/chrome/google-chrome", "Transmission /usr/bin/transmission-gtk"],
            Read().Select(program => $"{program.Name} {program.Program}"));
    }

    [Fact]
    public void Snaps_and_Flatpaks_are_known_in_their_own_way()
    {
        Entry("signal", "Signal", "/snap/bin/signal-desktop %U");
        Entry("chat", "Chat", "env BAMF=1 /snap/bin/other.chat", more: "X-SnapInstanceName=chat_two\n");
        Program("var/lib/flatpak/app/org.example.Gajim/current/active/files/bin/gajim");
        Entry("gajim", "Gajim", "/usr/bin/flatpak run --branch=stable --command=gajim org.example.Gajim", "var/lib/flatpak/exports/share/applications");
        Program("var/lib/flatpak/app/org.example.Fox/current/active/files/lib/fox/fox-bin");
        Text("var/lib/flatpak/app/org.example.Fox/current/active/files/bin/fox", "#!/bin/sh\nexec /app/lib/fox/fox-bin \"$@\"\n");
        Entry("fox", "Fox", "/usr/bin/flatpak run --command=fox org.example.Fox @@u %u @@", "var/lib/flatpak/exports/share/applications");

        Assert.Equal(["Chat  chat_two", "Fox /app/lib/fox/fox-bin ", "Gajim /app/bin/gajim ", "Signal  signal-desktop"], Read().Select(program => $"{program.Name} {program.Program} {program.Package}"));
    }

    /// <summary>A rule for them would fit nothing. While they run they can be chosen.</summary>
    [Fact]
    public void What_leads_to_no_program_is_left_out()
    {
        Text("usr/bin/script", "#!/usr/bin/python3\nprint(1)\n");
        Entry("script", "Script", "script");
        Entry("gone", "Gone", "/usr/bin/gone");
        Program("usr/bin/hidden");
        Entry("hidden", "Hidden", "hidden", more: "NoDisplay=true\n");
        Link("usr/bin/round", "/usr/bin/round");
        Entry("round", "Round", "/usr/bin/round");

        Assert.Empty(Read());
    }

    private List<SeenProgram> Read() =>
        [.. new LinuxMenu(new AppPlace(SystemKind.Linux, ["/opt", "/usr/lib"]), _root.FullName).Read([At("usr/share/applications"), At("var/lib/flatpak/exports/share/applications")]).OrderBy(program => program.Name, StringComparer.Ordinal)];

    private void Entry(string file, string name, string command, string folder = "usr/share/applications", string more = "") =>
        Text($"{folder}/{file}.desktop", $"[Desktop Entry]\nType=Application\nName={name}\nName[de]=Anders\nExec={command}\n{more}\n[Desktop Action New]\nExec=/usr/bin/other\n");

    private void Program(string path) => Text(path, "\u007fELF\u0002\u0001\u0001\0\0\0\0");

    private void Text(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    private void Link(string path, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.CreateSymbolicLink(At(path), target);
    }

    private string At(string path) => Path.Combine(_root.FullName, path);
}
