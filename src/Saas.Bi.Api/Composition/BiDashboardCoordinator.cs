using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Composition;

public enum KpiTaskOutcome
{
    Available = 0,
    Unavailable = 1,
    NotApplicable = 2,
    SecurityRejected = 3
}

public sealed record KpiTaskResult(
    KpiTaskOutcome Outcome,
    object? Data,
    string? ErrorCode)
{
    public static KpiTaskResult Available(object data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new KpiTaskResult(KpiTaskOutcome.Available, data, null);
    }

    public static KpiTaskResult Unavailable(string? errorCode = null) =>
        new(KpiTaskOutcome.Unavailable, null, errorCode);

    public static KpiTaskResult NotApplicable() =>
        new(KpiTaskOutcome.NotApplicable, null, null);

    public static KpiTaskResult SecurityRejected(string? errorCode = null) =>
        new(KpiTaskOutcome.SecurityRejected, null, errorCode ?? BiErrorCodes.ProviderSecurityRejected);
}

public sealed record KpiFetchTask(
    string KpiKey,
    Func<string, CancellationToken, Task<KpiTaskResult>> ExecuteAsync);

public sealed record BiDashboardCoordinationResult(
    bool IsAuthorized,
    EffectiveAuthorizationOutcome AuthorizationOutcome,
    string ErrorCode,
    string EvaluatedAtGmt6,
    IReadOnlyList<KpiEnvelope> Indicators)
{
    public static BiDashboardCoordinationResult Denied(
        EffectiveAuthorizationOutcome outcome,
        string errorCode,
        string evaluatedAtGmt6) =>
        new(false, outcome, errorCode, evaluatedAtGmt6, []);

    public static BiDashboardCoordinationResult Succeeded(
        string evaluatedAtGmt6,
        IReadOnlyList<KpiEnvelope> indicators) =>
        new(true, EffectiveAuthorizationOutcome.Authorized, string.Empty, evaluatedAtGmt6, indicators);
}

public sealed class BiDashboardCoordinator(
    IIdentityAuthorizationClient identityClient,
    TimeProvider timeProvider,
    ILogger<BiDashboardCoordinator> logger)
{
    public const int MaxIndicatorsPerDashboard = 8;

    private readonly IIdentityAuthorizationClient _identityClient = identityClient;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly ILogger<BiDashboardCoordinator> _logger = logger;

    public async Task<BiDashboardCoordinationResult> CoordinateAsync(
        BiActorContext actor,
        string bearerToken,
        IReadOnlyList<KpiFetchTask> tasks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);
        ArgumentNullException.ThrowIfNull(tasks);

        if (tasks.Count == 0 || tasks.Count > MaxIndicatorsPerDashboard)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tasks),
                $"A dashboard must coordinate between 1 and {MaxIndicatorsPerDashboard} indicators.");
        }

        var evaluatedAt = Gmt6Clock.FormatIsoGmt6(Gmt6Clock.NowGmt6(_timeProvider));

        var authResult = await _identityClient.VerifyEffectiveAuthorizationAsync(
            actor,
            bearerToken,
            cancellationToken);

        if (!authResult.IsAuthorized)
        {
            _logger.LogWarning(
                "Dashboard coordination denied by Identity (Outcome={Outcome}, ErrorCode={ErrorCode}, Role={Role}).",
                authResult.Outcome,
                authResult.ErrorCode,
                actor.Role);
            return BiDashboardCoordinationResult.Denied(authResult.Outcome, authResult.ErrorCode, evaluatedAt);
        }

        var results = await Task.WhenAll(tasks.Select(task => ExecuteSafeAsync(task, bearerToken, cancellationToken)));

        if (results.Any(r => r.Outcome == KpiTaskOutcome.SecurityRejected))
        {
            _logger.LogWarning(
                "Dashboard coordination halted due to provider security rejection (Role={Role}).",
                actor.Role);
            return BiDashboardCoordinationResult.Denied(
                EffectiveAuthorizationOutcome.Forbidden,
                BiErrorCodes.ProviderSecurityRejected,
                evaluatedAt);
        }

        var envelopes = new List<KpiEnvelope>(tasks.Count);
        for (var i = 0; i < tasks.Count; i++)
        {
            envelopes.Add(ToEnvelope(tasks[i].KpiKey, results[i], evaluatedAt));
        }

        return BiDashboardCoordinationResult.Succeeded(evaluatedAt, envelopes);
    }

    private async Task<KpiTaskResult> ExecuteSafeAsync(
        KpiFetchTask task,
        string bearerToken,
        CancellationToken cancellationToken)
    {
        try
        {
            return await task.ExecuteAsync(bearerToken, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("KPI fetch timed out (KpiKey={KpiKey}).", task.KpiKey);
            return KpiTaskResult.Unavailable();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(
                "KPI fetch failed due to transport error (KpiKey={KpiKey}, ErrorType={ErrorType}).",
                task.KpiKey,
                ex.GetType().Name);
            return KpiTaskResult.Unavailable();
        }
    }

    private static KpiEnvelope ToEnvelope(string kpiKey, KpiTaskResult result, string evaluatedAt) =>
        result.Outcome switch
        {
            KpiTaskOutcome.Available when result.Data is not null =>
                KpiEnvelope.Available(kpiKey, result.Data, evaluatedAt),
            KpiTaskOutcome.NotApplicable =>
                KpiEnvelope.NotApplicable(kpiKey, evaluatedAt),
            _ =>
                KpiEnvelope.Unavailable(kpiKey, evaluatedAt)
        };
}
