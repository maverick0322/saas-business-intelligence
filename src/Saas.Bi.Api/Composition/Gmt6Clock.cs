using System.Globalization;
using System.Text.RegularExpressions;

namespace Saas.Bi.Api.Composition;

internal static partial class Gmt6Clock
{
    public static readonly TimeSpan FixedOffset = TimeSpan.FromHours(-6);

    private static readonly string[] AllowedIsoGmt6Formats =
    [
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"
    ];

    public static DateTimeOffset NowGmt6(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return timeProvider.GetUtcNow().ToOffset(FixedOffset);
    }

    public static string FormatIsoGmt6(DateTimeOffset instant) =>
        instant.ToOffset(FixedOffset).ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ToStartOfDayGmt6(DateOnly date) =>
        new(date.Year, date.Month, date.Day, 0, 0, 0, FixedOffset);

    public static bool TryParseStrictGmt6Timestamp(string? raw, out DateTimeOffset parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(raw) || !StrictGmt6TimestampRegex().IsMatch(raw))
        {
            return false;
        }

        return DateTimeOffset.TryParseExact(
                   raw,
                   AllowedIsoGmt6Formats,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out parsed)
               && parsed.Offset == FixedOffset;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?-06:00$", RegexOptions.CultureInvariant)]
    private static partial Regex StrictGmt6TimestampRegex();
}
