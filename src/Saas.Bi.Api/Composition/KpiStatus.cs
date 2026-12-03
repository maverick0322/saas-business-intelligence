namespace Saas.Bi.Api.Composition;

public static class KpiStatus
{
    public const string Available = "AVAILABLE";
    public const string Unavailable = "UNAVAILABLE";
    public const string NotApplicable = "NOT_APPLICABLE";

    public static bool IsValid(string? status) =>
        status is Available or Unavailable or NotApplicable;
}
