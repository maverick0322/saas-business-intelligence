namespace Saas.Bi.Api.Integrations.Documents;

public sealed record TenantDocumentConsumptionDto(
    Guid TenantId,
    long TotalDocuments,
    long TotalSizeKb);

public sealed record DocumentsPlatformConsumptionDataDto(
    long TotalDocuments,
    long TotalSizeKb,
    IReadOnlyList<TenantDocumentConsumptionDto> ByTenant);

public sealed record DocumentsPlatformConsumptionEnvelopeDto(
    string KpiKey,
    string Status,
    DocumentsPlatformConsumptionDataDto? Data,
    ProviderCoverageDto Coverage,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6,
    string? Reason);
