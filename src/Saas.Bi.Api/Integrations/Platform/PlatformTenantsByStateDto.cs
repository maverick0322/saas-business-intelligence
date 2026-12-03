namespace Saas.Bi.Api.Integrations.Platform;

public static class PlatformOperationalStates
{
    public const string PendienteAdmin = "PENDIENTE_ADMIN";
    public const string Activa = "ACTIVA";
    public const string Suspendida = "SUSPENDIDA";

    public static bool IsValid(string? state) =>
        state is PendienteAdmin or Activa or Suspendida;
}

public sealed record PlatformOperationalStateCountDto(
    string OperationalState,
    long Count);

public sealed record PlatformTenantsByOperationalStateDataDto(
    long TotalTenants,
    IReadOnlyList<PlatformOperationalStateCountDto> ByOperationalState);

public sealed record PlatformTenantsByStateEnvelopeDto(
    string KpiKey,
    string Status,
    PlatformTenantsByOperationalStateDataDto? Data,
    string EvaluatedAt);
