using OnionHop.App.Start;
using OnionHop.Core.Runtime;

namespace OnionHop.App.Tests.Start;

public sealed class TextFilesTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_film_that_was_chosen_by_mistake_does_not_fill_the_memory(int over, bool isRead)
    {
        using var file = new MemoryStream(new byte[WindowFiles.MostLetters + over]);

        var error = await Record.ExceptionAsync(() => WindowFiles.ReadAsync(file));

        Assert.Equal(isRead, error is null);
        if (!isRead) Assert.IsType<IOException>(error);
    }

    /// <summary>On Linux it had the name of the program file, OnionHopV3.</summary>
    [Fact]
    public void The_window_for_a_file_is_called_like_the_program_on_Linux()
    {
        Assert.Equal("OnionHop", WindowFiles.TitleOn(SystemKind.Linux));
        Assert.All([SystemKind.Windows, SystemKind.MacOS], system => Assert.Null(WindowFiles.TitleOn(system)));
    }

    /// <summary>The editor of Windows puts a sign in front of the text that no bridge line has.</summary>
    [Fact]
    public async Task A_text_from_the_editor_of_Windows_begins_with_its_first_letter()
    {
        using var file = new MemoryStream([0xEF, 0xBB, 0xBF, .. "obfs4"u8]);

        Assert.Equal("obfs4", await WindowFiles.ReadAsync(file));
    }
}
