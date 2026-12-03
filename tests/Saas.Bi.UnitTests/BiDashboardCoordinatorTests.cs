using Microsoft.Extensions.Logging.Abstractions;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class BiDashboardCoordinatorTests
{
    private static readonly BiActorContext SuperAdminActor = new(Guid.NewGuid(), BiRoles.SuperAdmin, null);

    [Fact]
    public async Task Authorization_Denied_Does_Not_Invoke_Provider_Tasks()
    {
        var identityClient = new StubIdentityClient(
            EffectiveAuthorizationResult.Forbidden(BiErrorCodes.AccountDisabled));
        var coordinator = CreateCoordinator(identityClient);
        var providerInvoked = false;

        var result = await coordinator.CoordinateAsync(
            SuperAdminActor,
            "jwt-token",
            [new KpiFetchTask("kpi.1", (_, _) => { providerInvoked = true; return Task.FromResult(KpiTaskResult.Available(1)); })],
            TestContext.Current.CancellationToken);

        Assert.False(result.IsAuthorized);
        Assert.Equal(EffectiveAuthorizationOutcome.Forbidden, result.AuthorizationOutcome);
        Assert.Equal(BiErrorCodes.AccountDisabled, result.ErrorCode);
        Assert.False(providerInvoked);
    }

    [Fact]
    public async Task Partial_Failure_Preserves_Other_Available_And_NotApplicable_Kpis()
    {
        var identityClient = new StubIdentityClient(EffectiveAuthorizationResult.Authorized());
        var coordinator = CreateCoordinator(identityClient);

        var tasks = new List<KpiFetchTask>
        {
            new("kpi.zero", (_, _) => Task.FromResult(KpiTaskResult.Available(new { total = 0 }))),
            new("kpi.fail", (_, _) => throw new HttpRequestException("down")),
            new("kpi.na", (_, _) => Task.FromResult(KpiTaskResult.NotApplicable())),
            new("kpi.ok", (_, _) => Task.FromResult(KpiTaskResult.Available(new { total = 5 })))
        };

        var result = await coordinator.CoordinateAsync(
            SuperAdminActor,
            "jwt-token",
            tasks,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsAuthorized);
        Assert.EndsWith("-06:00", result.EvaluatedAtGmt6, StringComparison.Ordinal);
        Assert.Equal(4, result.Indicators.Count);
        Assert.Equal(KpiStatus.Available, result.Indicators[0].Status);
        Assert.Equal(KpiStatus.Unavailable, result.Indicators[1].Status);
        Assert.Null(result.Indicators[1].Data);
        Assert.Equal(KpiStatus.NotApplicable, result.Indicators[2].Status);
        Assert.Null(result.Indicators[2].Data);
        Assert.Equal(KpiStatus.Available, result.Indicators[3].Status);
    }

    [Fact]
    public async Task Provider_Security_Rejection_Denies_Whole_Dashboard()
    {
        var identityClient = new StubIdentityClient(EffectiveAuthorizationResult.Authorized());
        var coordinator = CreateCoordinator(identityClient);

        var tasks = new List<KpiFetchTask>
        {
            new("kpi.ok", (_, _) => Task.FromResult(KpiTaskResult.Available(new { total = 1 }))),
            new("kpi.rejected", (_, _) => Task.FromResult(KpiTaskResult.SecurityRejected()))
        };

        var result = await coordinator.CoordinateAsync(
            SuperAdminActor,
            "jwt-token",
            tasks,
            TestContext.Current.CancellationToken);

        Assert.False(result.IsAuthorized);
        Assert.Equal(BiErrorCodes.ProviderSecurityRejected, result.ErrorCode);
        Assert.Empty(result.Indicators);
    }

    [Fact]
    public async Task Caller_Cancellation_Propagates_OperationCanceledException()
    {
        var identityClient = new StubIdentityClient(EffectiveAuthorizationResult.Authorized());
        var coordinator = CreateCoordinator(identityClient);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var tasks = new List<KpiFetchTask>
        {
            new("kpi.cancelled", (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(KpiTaskResult.Available(1));
            })
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            coordinator.CoordinateAsync(SuperAdminActor, "jwt-token", tasks, cts.Token));
    }

    [Fact]
    public async Task Identity_Is_Verified_Exactly_Once_Before_Any_Provider_And_Tasks_Run_Concurrently()
    {
        var events = new List<string>();
        var identityCalls = 0;
        var identityClient = new RecordingIdentityClient(() =>
        {
            Interlocked.Increment(ref identityCalls);
            lock (events)
            {
                events.Add("identity");
            }
            return EffectiveAuthorizationResult.Authorized();
        });

        var coordinator = CreateCoordinator(identityClient);

        var task1Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task2Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = new List<KpiFetchTask>
        {
            new("kpi.1", async (_, ct) =>
            {
                lock (events) { events.Add("provider-1"); }
                task1Entered.TrySetResult();
                await task2Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                return KpiTaskResult.Available(1);
            }),
            new("kpi.2", async (_, ct) =>
            {
                lock (events) { events.Add("provider-2"); }
                task2Entered.TrySetResult();
                await task1Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                return KpiTaskResult.Available(2);
            }),
            new("kpi.3", (_, _) => Task.FromResult(KpiTaskResult.Available(3))),
            new("kpi.4", (_, _) => Task.FromResult(KpiTaskResult.Available(4)))
        };

        var result = await coordinator.CoordinateAsync(
            SuperAdminActor,
            "jwt-token",
            tasks,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsAuthorized);
        Assert.Equal(1, identityCalls);
        Assert.Equal("identity", events[0]);
        Assert.Equal(4, result.Indicators.Count);
    }

    [Fact]
    public async Task Concurrent_Dashboards_For_Two_Tenants_Isolate_Bearer_Tokens()
    {
        var identityClient = new EchoTokenIdentityClient();
        var coordinator = CreateCoordinator(identityClient);

        var tenant1Barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tenant2Barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var actor1 = new BiActorContext(Guid.NewGuid(), BiRoles.AdminClinica, Guid.NewGuid());
        var actor2 = new BiActorContext(Guid.NewGuid(), BiRoles.AdminClinica, Guid.NewGuid());

        var call1 = coordinator.CoordinateAsync(
            actor1,
            "token-tenant-1",
            [new KpiFetchTask("kpi.1", async (token, ct) =>
            {
                tenant1Barrier.TrySetResult();
                await tenant2Barrier.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                return KpiTaskResult.Available(token);
            })],
            TestContext.Current.CancellationToken);

        var call2 = coordinator.CoordinateAsync(
            actor2,
            "token-tenant-2",
            [new KpiFetchTask("kpi.1", async (token, ct) =>
            {
                tenant2Barrier.TrySetResult();
                await tenant1Barrier.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                return KpiTaskResult.Available(token);
            })],
            TestContext.Current.CancellationToken);

        var results = await Task.WhenAll(call1, call2);

        Assert.Equal("token-tenant-1", results[0].Indicators[0].Data);
        Assert.Equal("token-tenant-2", results[1].Indicators[0].Data);
    }

    private static BiDashboardCoordinator CreateCoordinator(IIdentityAuthorizationClient identityClient)
    {
        var fixedTime = new FixedTimeProvider(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        return new BiDashboardCoordinator(identityClient, fixedTime, NullLogger<BiDashboardCoordinator>.Instance);
    }

    private sealed class StubIdentityClient(EffectiveAuthorizationResult result) : IIdentityAuthorizationClient
    {
        public Task<EffectiveAuthorizationResult> VerifyEffectiveAuthorizationAsync(
            BiActorContext actor,
            string bearerToken,
            CancellationToken cancellationToken) => Task.FromResult(result);
    }

    private sealed class RecordingIdentityClient(Func<EffectiveAuthorizationResult> callback) : IIdentityAuthorizationClient
    {
        public Task<EffectiveAuthorizationResult> VerifyEffectiveAuthorizationAsync(
            BiActorContext actor,
            string bearerToken,
            CancellationToken cancellationToken) => Task.FromResult(callback());
    }

    private sealed class EchoTokenIdentityClient : IIdentityAuthorizationClient
    {
        public Task<EffectiveAuthorizationResult> VerifyEffectiveAuthorizationAsync(
            BiActorContext actor,
            string bearerToken,
            CancellationToken cancellationToken) =>
            Task.FromResult(EffectiveAuthorizationResult.Authorized());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
