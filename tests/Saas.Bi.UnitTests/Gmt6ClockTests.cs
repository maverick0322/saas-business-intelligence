using Saas.Bi.Api.Composition;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class Gmt6ClockTests
{
    [Theory]
    [InlineData("2026-12-02T19:50:00-06:00")]
    [InlineData("2026-12-02T19:50:00.1-06:00")]
    [InlineData("2026-12-02T19:50:00.1234567-06:00")]
    public void Strict_Gmt6_Timestamp_Accepts_Valid_Iso8601_With_Minus0600_Offset(string raw)
    {
        Assert.True(Gmt6Clock.TryParseStrictGmt6Timestamp(raw, out var parsed));
        Assert.Equal(Gmt6Clock.FixedOffset, parsed.Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-12-02T19:50:00")]
    [InlineData("2026-12-02T19:50:00Z")]
    [InlineData("2026-12-02T19:50:00+00:00")]
    [InlineData("2026-12-02T19:50:00-05:00")]
    [InlineData("2026-12-02T19:50:00-0600")]
    [InlineData("2026-02-30T19:50:00-06:00")]
    [InlineData("2026-12-02T25:00:00-06:00")]
    [InlineData(" 2026-12-02T19:50:00-06:00")]
    [InlineData("2026-12-02 19:50:00-06:00")]
    public void Strict_Gmt6_Timestamp_Rejects_Missing_Offset_Wrong_Offset_And_Impossible_Dates(string? raw)
    {
        Assert.False(Gmt6Clock.TryParseStrictGmt6Timestamp(raw, out _));
    }
}
