using System.Globalization;

namespace Saas.Bi.Api.Composition;

internal static class Gmt6Clock
{
    public static readonly TimeSpan FixedOffset = TimeSpan.FromHours(-6);

    public static DateTimeOffset NowGmt6(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return timeProvider.GetUtcNow().ToOffset(FixedOffset);
    }

    public static string FormatIsoGmt6(DateTimeOffset instant) =>
        instant.ToOffset(FixedOffset).ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ToStartOfDayGmt6(DateOnly date) =>
        new(date.Year, date.Month, date.Day, 0, 0, 0, FixedOffset);
}
