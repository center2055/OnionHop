using OnionHop.App.Start;

namespace OnionHop.App.Tests.Start;

public sealed class StartOrderTests
{
    [Theory]
    [InlineData("Open")]
    [InlineData("OpenInTray", "--minimized")]
    [InlineData("OpenInTray", "--MINIMIZED")]
    [InlineData("ShutdownExisting", "--shutdown-existing")]
    [InlineData("ShutdownExisting", "--shutdown-existing", "--minimized")]
    [InlineData("RemoveLeftovers", "--remove-leftovers")]
    [InlineData("DisableTorOnlyMode", "--disable-tor-only-mode")]
    [InlineData("Open", "-psn_0_12345")]
    [InlineData("Open", "minimized")]
    public void The_arguments_say_what_the_start_is_for(string order, params string[] arguments) => Assert.Equal(order, $"{StartOrders.Of(arguments)}");
}
