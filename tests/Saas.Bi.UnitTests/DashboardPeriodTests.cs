using Saas.Bi.Api.Composition;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class DashboardPeriodTests
{
    [Fact]
    public void Both_Null_Returns_True_With_Null_Period()
    {
        var ok = DashboardPeriod.TryParse(null, null, out var period, out var errorCode);

        Assert.True(ok);
        Assert.Null(period);
        Assert.Null(errorCode);
    }

    [Theory]
    [InlineData("2026-12-01", null)]
    [InlineData(null, "2026-12-01")]
    [InlineData("2026/12/01", "2026-12-02")]
    [InlineData("2026-12-05", "2026-12-01")]
    [InlineData("9999-12-31", "9999-12-31")]
    public void Invalid_Period_Inputs_Return_False(string? from, string? to)
    {
        var ok = DashboardPeriod.TryParse(from, to, out var period, out var errorCode);

        Assert.False(ok);
        Assert.Null(period);
        Assert.Equal(BiErrorCodes.InvalidPeriodRange, errorCode);
    }

    [Fact]
    public void Valid_Single_Day_Converts_To_HalfOpen_Gmt6_Interval()
    {
        var ok = DashboardPeriod.TryParse("2026-12-02", "2026-12-02", out var period, out var errorCode);

        Assert.True(ok);
        Assert.Null(errorCode);
        Assert.NotNull(period);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(-6)), period.StartInclusiveGmt6);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.FromHours(-6)), period.EndExclusiveGmt6);
    }
}
