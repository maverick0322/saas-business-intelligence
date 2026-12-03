namespace Saas.Bi.Api.Integrations.Agenda;

public static class AgendaAppointmentStatuses
{
    public const string Programada = "PROGRAMADA";
    public const string Confirmada = "CONFIRMADA";
    public const string EnCurso = "EN_CURSO";
    public const string Completada = "COMPLETADA";
    public const string Cancelada = "CANCELADA";
    public const string NoAsistio = "NO_ASISTIO";

    public static readonly IReadOnlyList<string> All =
    [
        Programada,
        Confirmada,
        EnCurso,
        Completada,
        Cancelada,
        NoAsistio
    ];
}

public sealed record AgendaStatusBreakdownDto(
    long Programada,
    long Confirmada,
    long EnCurso,
    long Completada,
    long Cancelada,
    long NoAsistio)
{
    public long Sum() => checked(Programada + Confirmada + EnCurso + Completada + Cancelada + NoAsistio);
}

public sealed record TenantAgendaActivityDto(
    Guid TenantId,
    long Total,
    AgendaStatusBreakdownDto ByStatus);

public sealed record AgendaPlatformActivityDataDto(
    long Total,
    AgendaStatusBreakdownDto ByStatus,
    IReadOnlyList<TenantAgendaActivityDto> ByTenant);

public sealed record AgendaPlatformActivityEnvelopeDto(
    string KpiKey,
    string Status,
    AgendaPlatformActivityDataDto? Data,
    ProviderCoverageDto Coverage,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6,
    string? Reason);

public sealed record AgendaClinicActivityDataDto(
    long Total,
    AgendaStatusBreakdownDto ByStatus);

public sealed record AgendaClinicActivityEnvelopeDto(
    string KpiKey,
    string Status,
    AgendaClinicActivityDataDto? Data,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6);
