using System;
using System.Collections.Generic;
using System.Linq;
using OnionHopV3.App.Services;
using OnionHopV3.App.ViewModels;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>The lists behind the split tunneling app picker, which reads them when it opens and writes them on Apply.</summary>
public sealed class HybridAppListTests
{
    [Fact]
    public void Names_with_spaces_survive_saving_and_opening_the_picker_again()
    {
        string[] chosen = ["Epic Games Launcher.exe", "discord.exe", "Battle.net Launcher.exe"];

        var saved = HybridAppList.Parse(HybridAppList.Join(chosen));
        var picker = new AppPickerViewModel(["", "", ""], saved, [], [new RunningAppInfo("Epic Games Launcher.exe", "Epic Games Launcher")]);

        Assert.Equal(chosen, saved);
        Assert.Equal(AppPickerViewModel.ModeTor, Assert.Single(picker.Apps).Mode);
    }

    [Fact]
    public void A_list_typed_with_spaces_or_commas_between_the_names_is_still_read()
    {
        Assert.Equal(
            ["chrome.exe", "firefox.exe", "steam.exe"],
            HybridAppList.Parse("chrome.exe firefox.exe,steam.exe"));
    }

    [Fact]
    public void A_path_with_spaces_gives_the_program_name()
    {
        Assert.Equal(["Epic Games Launcher.exe"], HybridAppList.Parse("\"C:\\Program Files\\Epic Games\\Epic Games Launcher.exe\""));
    }
}
