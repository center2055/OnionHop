using OnionHop.Core;

namespace OnionHop.Tests;

public sealed class LayoutTests
{
    [Fact]
    public void The_product_keeps_its_name() => Assert.Equal("OnionHop", Contracts.ProductName);
}
