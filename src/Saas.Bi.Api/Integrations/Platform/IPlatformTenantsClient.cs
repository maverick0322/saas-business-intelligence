namespace Saas.Bi.Api.Integrations.Platform;

public enum ProviderFetchOutcome
{
    Success = 0,
    SecurityRejected = 1,
    Unavailable = 2
}

public sealed record ProviderFetchResult<TData>(
    ProviderFetchOutcome Outcome,
    TData? Data,
    string ErrorCode)
{
    public bool IsSuccess => Outcome == ProviderFetchOutcome.Success && Data is not null;

    public static ProviderFetchResult<TData> Success(TData data) =>
        new(ProviderFetchOutcome.Success, data, string.Empty);

    public static ProviderFetchResult<TData> SecurityRejected(string errorCode) =>
        new(ProviderFetchOutcome.SecurityRejected, default, errorCode);

    public static ProviderFetchResult<TData> Unavailable(string errorCode) =>
        new(ProviderFetchOutcome.Unavailable, default, errorCode);
}

public interface IPlatformTenantsClient
{
    Task<ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>> GetTenantsByOperationalStateAsync(
        string bearerToken,
        CancellationToken cancellationToken);

    Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>> GetContractedCapacityAsync(
        string bearerToken,
        CancellationToken cancellationToken);
}
