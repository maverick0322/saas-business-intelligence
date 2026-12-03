using System.Globalization;

namespace Saas.Bi.Api.Composition;

public sealed record DashboardPeriod(
    DateOnly FromDateGmt6,
    DateOnly ToDateGmt6,
    DateTimeOffset StartInclusiveGmt6,
    DateTimeOffset EndExclusiveGmt6)
{
    private const string ExactDateFormat = "yyyy-MM-dd";

    public static bool TryParse(
        string? fromDateGmt6,
        string? toDateGmt6,
        out DashboardPeriod? period,
        out string? errorCode)
    {
        period = null;
        errorCode = null;

        if (fromDateGmt6 is null && toDateGmt6 is null)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(fromDateGmt6) || string.IsNullOrWhiteSpace(toDateGmt6))
        {
            errorCode = BiErrorCodes.InvalidPeriodRange;
            return false;
        }

        if (!DateOnly.TryParseExact(fromDateGmt6, ExactDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(toDateGmt6, ExactDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var to))
        {
            errorCode = BiErrorCodes.InvalidPeriodRange;
            return false;
        }

        if (from > to || to == DateOnly.MaxValue)
        {
            errorCode = BiErrorCodes.InvalidPeriodRange;
            return false;
        }

        var startInclusive = Gmt6Clock.ToStartOfDayGmt6(from);
        var endExclusive = Gmt6Clock.ToStartOfDayGmt6(to.AddDays(1));

        period = new DashboardPeriod(from, to, startInclusive, endExclusive);
        return true;
    }
}
