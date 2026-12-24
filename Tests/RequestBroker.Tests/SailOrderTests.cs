using Xunit;

namespace valheimCLI.Tests;

public class SailOrderTests
{
    [Theory]
    [InlineData("stop", true)]
    [InlineData("half -1 0.5", true)]
    [InlineData("full 1 10", true)]
    [InlineData("full 1.1 10", false)]
    [InlineData("full NaN 10", false)]
    [InlineData("full 0 Infinity", false)]
    [InlineData("half 0 0", false)]
    [InlineData("slow 0", false)]
    [InlineData("3 0 1", false)]
    public void Parse(string input, bool valid)
    {
        Assert.Equal(valid, SailOrder.TryParse(("cli_ship_sail " + input).Split(' '), out _));
    }

    [Theory]
    [InlineData("half", true)]
    [InlineData("full", true)]
    [InlineData("slow", false)]
    [InlineData("back", false)]
    public void Crew(string speed, bool canLeaveHelm)
    {
        SailOrder order = new() { Speed = speed };
        Assert.Null(order.Check(true, true, true, false));
        Assert.Equal(canLeaveHelm, order.Check(true, true, false, false) == null);
        Assert.NotNull(order.Check(false, true, true, false));
        Assert.NotNull(order.Check(true, false, false, false));
        Assert.NotNull(order.Check(true, true, true, true));
    }
}
