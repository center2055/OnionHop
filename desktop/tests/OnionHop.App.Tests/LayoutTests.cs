namespace OnionHop.App.Tests;

public sealed class LayoutTests
{
    [Fact]
    public void The_program_file_keeps_its_old_name() =>
        Assert.Equal("OnionHopV3", typeof(OnionHop.App.AppMarker).Assembly.GetName().Name);
}
