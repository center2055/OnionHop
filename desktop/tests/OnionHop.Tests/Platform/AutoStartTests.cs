using System.Text;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Platform.Start;

namespace OnionHop.Tests.Platform;

/// <summary>What OnionHop tells each system to start it with the computer. The registry and the folders are never touched here.</summary>
public sealed class AutoStartTests
{
    private const string Windows = @"C:\Users\Jane Doe\AppData\Local\Programs\OnionHop V3\OnionHopV3.exe";
    private const string Mounted = "/tmp/.mount_OnionHq3XyZa/usr/bin/OnionHopV3";
    private const string AppImage = "/home/jane/My Apps/OnionHop-x86_64.AppImage";
    private const string Mac = "/Applications/R&D <b>/OnionHop.app/Contents/MacOS/OnionHopV3";

    [Fact]
    public async Task Windows_gets_the_path_in_quotes()
    {
        var place = new MemoryPlace();
        var start = Start(SystemKind.Windows, place, Windows);

        await start.SetAsync(StartWithComputer.Window);
        Assert.Equal($"\"{Windows}\"", place.Entry);
        await start.SetAsync(StartWithComputer.Tray);
        Assert.Equal($"\"{Windows}\" --minimized", place.Entry);
        await start.SetAsync(StartWithComputer.Off);
        Assert.Null(place.Entry);
    }

    [Fact]
    public async Task Linux_gets_a_desktop_entry()
    {
        var place = new MemoryPlace();

        await Start(SystemKind.Linux, place, "/opt/onionhop/OnionHopV3").SetAsync(StartWithComputer.Tray);

        Assert.Equal(
            """
            [Desktop Entry]
            Type=Application
            Name=OnionHop
            Exec="/opt/onionhop/OnionHopV3" --minimized
            X-GNOME-Autostart-enabled=true
            Hidden=false
            NoDisplay=false
            Comment=Route traffic through Tor

            """.ReplaceLineEndings("\n"),
            place.Entry);
    }

    [Fact]
    public async Task MacOS_gets_a_launch_agent()
    {
        var place = new MemoryPlace();

        await Start(SystemKind.MacOS, place, Mac).SetAsync(StartWithComputer.Tray);

        Assert.Equal(
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
              <dict>
                <key>Label</key>
                <string>com.onionhop.autostart</string>
                <key>ProgramArguments</key>
                <array>
                  <string>/Applications/R&amp;D &lt;b&gt;/OnionHop.app/Contents/MacOS/OnionHopV3</string>
                  <string>--minimized</string>
                </array>
                <key>RunAtLoad</key>
                <true />
              </dict>
            </plist>

            """.ReplaceLineEndings("\n"),
            place.Entry);
        Assert.Equal(Mac, AutoStartEntry.ProgramInMac(place.Entry!));
    }

    [Theory]
    [InlineData(Mounted, AppImage, "/tmp/.mount_OnionHq3XyZa", AppImage)]
    [InlineData(Mounted, AppImage, "/tmp/.mount_OnionHq3XyZa/", AppImage)]
    // Not an AppImage, or started from one that is another program, such as a terminal.
    [InlineData("/opt/onionhop/OnionHopV3", null, null, "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop/OnionHopV3", "", "", "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop/OnionHopV3", "/home/jane/Terminal.AppImage", "/tmp/.mount_TermabcdEF", "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop-2/OnionHopV3", "/home/jane/Other.AppImage", "/opt/onionhop", "/opt/onionhop-2/OnionHopV3")]
    [InlineData(null, AppImage, "/tmp/.mount_OnionHq3XyZa", null)]
    public void An_AppImage_is_started_by_its_own_file(string? process, string? appImage, string? appFolder, string? expected) =>
        Assert.Equal(expected, AutoStartEntry.ProgramPath(process, appImage, appFolder));

    [Theory]
    [InlineData("/opt/onionhop/OnionHopV3")]
    [InlineData(AppImage)]
    [InlineData("/home/jane/100% \"Tor\" $HOME `id` a\\b\\\\c (1) 'x' ; & #/OnionHop %f.AppImage")]
    public void A_Linux_desktop_starts_exactly_this_program(string program)
    {
        Assert.Equal([program], Launch(AutoStartEntry.LinuxCommand(program, isMinimized: false)));
        Assert.Equal([program, "--minimized"], Launch(AutoStartEntry.LinuxCommand(program, isMinimized: true)));
        Assert.Equal(program, AutoStartEntry.ProgramInLinux($"Exec={AutoStartEntry.LinuxCommand(program, isMinimized: true)}"));
    }

    [Fact]
    public void The_Linux_command_is_quoted_as_the_specification_shows() =>
        Assert.Equal(@"""/a\\$b\\\\c%%d""", AutoStartEntry.LinuxCommand(@"/a$b\c%d", isMinimized: false));

    [Theory]
    [InlineData(Mounted)]
    [InlineData(Mounted + " --minimized")]
    [InlineData(AppImage)] // Without quotes the desktop looks for "/home/jane/My".
    [InlineData("\"/home/jane/Downloads/OnionHop-x86_64.AppImage\" --minimized")] // The file has been moved.
    public async Task A_Linux_entry_that_starts_nothing_is_repaired(string command)
    {
        // The settings of a desktop have switched it off, and that stays.
        var entry = $"[Desktop Entry]\nType=Application\nExec={command}\nX-GNOME-Autostart-enabled=false\nHidden=true\n";
        var place = new MemoryPlace { Entry = entry };

        await Start(SystemKind.Linux, place, AppImage).RepairAsync(StartWithComputer.Tray);

        Assert.Equal(entry.Replace(command, $"\"{AppImage}\" --minimized", StringComparison.Ordinal), place.Entry);
    }

    [Theory]
    [InlineData("\"/opt/onionhop/OnionHopV3\" --minimized")]
    [InlineData("/opt/onionhop/OnionHopV3")]
    [InlineData("env LANG=de /somewhere/OnionHopV3")]
    [InlineData("sh -c \"sleep 20; /somewhere/OnionHopV3\"")]
    [InlineData("")]
    public async Task A_Linux_entry_that_works_or_is_not_ours_stays(string command)
    {
        var entry = $"[Desktop Entry]\nExec={command}\n";
        var place = new MemoryPlace { Entry = entry };

        await Start(SystemKind.Linux, place, "/opt/onionhop/OnionHopV3").RepairAsync(StartWithComputer.Window);

        Assert.Equal(entry, place.Entry);
    }

    [Fact]
    public async Task On_Windows_and_macOS_too_only_an_entry_without_its_program_is_repaired()
    {
        var windows = new MemoryPlace { Entry = @"""D:\Old\OnionHopV3.exe"" --minimized" };
        await Start(SystemKind.Windows, windows, Windows).RepairAsync(StartWithComputer.Window);
        Assert.Equal($"\"{Windows}\"", windows.Entry);

        var mac = new MemoryPlace { Entry = AutoStartEntry.ForMac("com.onionhop.autostart", "/Volumes/OnionHop/OnionHopV3", isMinimized: true) };
        await Start(SystemKind.MacOS, mac, Mac).RepairAsync(StartWithComputer.Tray);
        Assert.Equal(Mac, AutoStartEntry.ProgramInMac(mac.Entry!));

        var foreign = new MemoryPlace { Entry = "no xml at all" };
        await Start(SystemKind.MacOS, foreign, Mac).RepairAsync(StartWithComputer.Tray);
        Assert.Equal("no xml at all", foreign.Entry);
    }

    [Fact]
    public async Task Nothing_is_repaired_that_is_switched_off_or_missing()
    {
        var off = new MemoryPlace { Entry = "\"D:\\Old\\OnionHopV3.exe\"" };
        await Start(SystemKind.Windows, off, Windows).RepairAsync(StartWithComputer.Off);
        Assert.Equal("\"D:\\Old\\OnionHopV3.exe\"", off.Entry);

        // Somebody has removed it in the settings of the system.
        var gone = new MemoryPlace();
        await Start(SystemKind.Windows, gone, Windows).RepairAsync(StartWithComputer.Tray);
        Assert.Null(gone.Entry);
    }

    [Fact]
    public async Task A_place_that_may_not_be_written_is_told_as_one_kind_of_error()
    {
        var error = await Assert.ThrowsAsync<IOException>(() => Start(SystemKind.Windows, new ClosedPlace(), Windows).SetAsync(StartWithComputer.Tray));
        Assert.Equal("closed", error.Message);
        await Assert.ThrowsAsync<IOException>(() => Start(SystemKind.Windows, new MemoryPlace(), null).SetAsync(StartWithComputer.Tray));
    }

    [Fact]
    public void The_file_of_3_x_goes_when_ours_is_written()
    {
        var folder = Directory.CreateTempSubdirectory("onionhop-start-");
        try
        {
            var (ours, old) = (Path.Combine(folder.FullName, "agents", "new.plist"), Path.Combine(folder.FullName, "old.plist"));
            File.WriteAllText(old, "old");
            var place = new FilePlace(ours, old);

            Assert.Null(place.Read());
            place.Write("entry");
            Assert.Equal("entry", place.Read());
            Assert.False(File.Exists(old));

            place.Remove();
            place.Remove();
            Assert.Null(place.Read());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static AutoStart Start(SystemKind system, IAutoStartPlace place, string? program) =>
        new(system, place, program, "com.onionhop.autostart", path => path == program);

    /// <summary>What a desktop makes of a command: first the backslashes of the text, then the quotes, then the placeholders.</summary>
    private static List<string> Launch(string value)
    {
        var text = value.Replace(@"\\", @"\", StringComparison.Ordinal);
        var words = new List<string>();
        var word = new StringBuilder();
        var (quoted, started) = (false, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                (quoted, started) = (!quoted, true);
            }
            else if (c == ' ' && !quoted)
            {
                if (started) words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else
            {
                if (quoted && c == '\\') c = text[++i];
                else Assert.False(quoted && c is '$' or '`', $"{c} needs a backslash");
                if (c == '%') Assert.Equal('%', text[++i]);
                word.Append(c);
                started = true;
            }
        }

        if (started) words.Add(word.ToString());
        return words;
    }

    private sealed class MemoryPlace : IAutoStartPlace
    {
        public string? Entry { get; set; }

        public string? Read() => Entry;

        public void Write(string entry) => Entry = entry;

        public void Remove() => Entry = null;
    }

    private sealed class ClosedPlace : IAutoStartPlace
    {
        public string? Read() => null;

        public void Write(string entry) => throw new UnauthorizedAccessException("closed");

        public void Remove() => throw new UnauthorizedAccessException("closed");
    }
}
