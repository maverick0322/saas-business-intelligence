namespace Saas.Bi.Api.Integrations.Agenda;

public static class OperatingRoomReservationStatuses
{
    public const string PendienteConfirmacion = "PENDIENTE_CONFIRMACION";
    public const string Confirmada = "CONFIRMADA";
    public const string Rechazada = "RECHAZADA";
    public const string Cancelada = "CANCELADA";
    public const string Completada = "COMPLETADA";

    public static readonly IReadOnlyList<string> All =
    [
        PendienteConfirmacion,
        Confirmada,
        Rechazada,
        Cancelada,
        Completada
    ];
}

public sealed record OperatingRoomStatusBreakdownDto(
    long PendienteConfirmacion,
    long Confirmada,
    long Rechazada,
    long Cancelada,
    long Completada)
{
    public long Sum() => checked(PendienteConfirmacion + Confirmada + Rechazada + Cancelada + Completada);
}

public sealed record OperatingRoomUsageByRoomDto(
    Guid OperatingRoomId,
    string RoomCode,
    string RoomName,
    bool Active,
    long TotalReservations,
    long ConfirmedCount,
    long CompletedCount,
    long PendingCount,
    long RejectedCount,
    long CancelledCount,
    decimal ConfirmedHours,
    decimal UtilizationRatePct);

public sealed record AgendaOperatingRoomsDataDto(
    long TotalOperatingRooms,
    long ActiveOperatingRooms,
    long TotalReservations,
    OperatingRoomStatusBreakdownDto ByStatus,
    decimal ConfirmedHours,
    decimal PendingHours,
    IReadOnlyList<OperatingRoomUsageByRoomDto> ByRoom);

public sealed record AgendaOperatingRoomsEnvelopeDto(
    string KpiKey,
    string Status,
    AgendaOperatingRoomsDataDto? Data,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6);
