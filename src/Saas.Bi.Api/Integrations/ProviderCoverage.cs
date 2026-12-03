using System.Text.Json;

namespace Saas.Bi.Api.Integrations;

public sealed record ProviderCoverageDto(
    string Source,
    bool IsAuthoritativeGlobal,
    int ConfiguredTenantCount,
    int CoveredTenantCount,
    IReadOnlyList<Guid> CoveredTenantIds,
    IReadOnlyList<Guid> UnavailableTenantIds);

internal static class ProviderCoverageValidator
{
    public const string ExpectedSource = "CONFIGURED_TENANT_DATABASES";

    public static bool TryParse(JsonElement element, out ProviderCoverageDto? coverage)
    {
        coverage = null;
        if (element.ValueKind != JsonValueKind.Object || !ProviderJsonHelper.HasUniquePropertyNames(element))
        {
            return false;
        }

        if (!ProviderJsonHelper.TryReadRequiredString(element, "source", out var source)
            || !string.Equals(source, ExpectedSource, StringComparison.Ordinal)
            || !ProviderJsonHelper.TryReadRequiredBool(element, "isAuthoritativeGlobal", out var isAuthoritativeGlobal)
            || isAuthoritativeGlobal
            || !ProviderJsonHelper.TryReadNonNegativeInt64(element, "configuredTenantCount", out var configuredLong)
            || configuredLong > int.MaxValue
            || !ProviderJsonHelper.TryReadNonNegativeInt64(element, "coveredTenantCount", out var coveredLong)
            || coveredLong > int.MaxValue)
        {
            return false;
        }

        if (!element.TryGetProperty("coveredTenantIds", out var coveredEl)
            || !TryReadUniqueGuidArray(coveredEl, out var coveredIds)
            || !element.TryGetProperty("unavailableTenantIds", out var unavailableEl)
            || !TryReadUniqueGuidArray(unavailableEl, out var unavailableIds))
        {
            return false;
        }

        var configuredCount = (int)configuredLong;
        var coveredCount = (int)coveredLong;

        if (coveredIds.Count != coveredCount
            || coveredIds.Count + unavailableIds.Count != configuredCount
            || coveredIds.Overlaps(unavailableIds))
        {
            return false;
        }

        coverage = new ProviderCoverageDto(
            source,
            isAuthoritativeGlobal,
            configuredCount,
            coveredCount,
            coveredIds.ToArray(),
            unavailableIds.ToArray());
        return true;
    }

    public static bool IsAvailableCoverageValid(
        ProviderCoverageDto coverage,
        IReadOnlyCollection<Guid> dataTenantIds,
        IReadOnlySet<Guid> knownPlatformTenantIds,
        IReadOnlySet<Guid> requiredTenantIds)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(dataTenantIds);
        ArgumentNullException.ThrowIfNull(knownPlatformTenantIds);
        ArgumentNullException.ThrowIfNull(requiredTenantIds);

        if (coverage.UnavailableTenantIds.Count > 0 || coverage.ConfiguredTenantCount == 0)
        {
            return false;
        }

        var coveredSet = coverage.CoveredTenantIds.ToHashSet();
        if (dataTenantIds.Count != coveredSet.Count)
        {
            return false;
        }

        foreach (var dataTenantId in dataTenantIds)
        {
            if (!coveredSet.Contains(dataTenantId))
            {
                return false;
            }
        }

        foreach (var coveredId in coveredSet)
        {
            if (!knownPlatformTenantIds.Contains(coveredId))
            {
                return false;
            }
        }

        foreach (var requiredId in requiredTenantIds)
        {
            if (!coveredSet.Contains(requiredId))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadUniqueGuidArray(JsonElement arrayEl, out HashSet<Guid> result)
    {
        result = [];
        if (arrayEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in arrayEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String
                || !Guid.TryParse(item.GetString(), out var guid)
                || guid == Guid.Empty
                || !result.Add(guid))
            {
                return false;
            }
        }

        return true;
    }
}
