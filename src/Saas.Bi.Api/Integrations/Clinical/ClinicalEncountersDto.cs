namespace Saas.Bi.Api.Integrations.Clinical;

public sealed record SpecialistCompletedEncountersDto(
    Guid SpecialistId,
    long CompletedEncounters);

public sealed record ClinicEncountersDataDto(
    long CompletedEncounters,
    IReadOnlyList<SpecialistCompletedEncountersDto> BySpecialist);

public sealed record ClinicEncountersEnvelopeDto(
    string KpiKey,
    string Status,
    ClinicEncountersDataDto? Data,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6,
    string? Reason);
