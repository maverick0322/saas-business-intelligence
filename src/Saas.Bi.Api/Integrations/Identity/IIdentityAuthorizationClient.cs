using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Integrations.Identity;

public enum EffectiveAuthorizationOutcome
{
    Authorized = 0,
    Unauthenticated = 1,
    Forbidden = 2,
    ServiceUnavailable = 3
}

public sealed record EffectiveAuthorizationResult(
    EffectiveAuthorizationOutcome Outcome,
    string ErrorCode)
{
    public bool IsAuthorized => Outcome == EffectiveAuthorizationOutcome.Authorized;

    public static EffectiveAuthorizationResult Authorized() =>
        new(EffectiveAuthorizationOutcome.Authorized, string.Empty);

    public static EffectiveAuthorizationResult Unauthenticated(string errorCode) =>
        new(EffectiveAuthorizationOutcome.Unauthenticated, errorCode);

    public static EffectiveAuthorizationResult Forbidden(string errorCode) =>
        new(EffectiveAuthorizationOutcome.Forbidden, errorCode);

    public static EffectiveAuthorizationResult ServiceUnavailable(string errorCode) =>
        new(EffectiveAuthorizationOutcome.ServiceUnavailable, errorCode);
}

public interface IIdentityAuthorizationClient
{
    Task<EffectiveAuthorizationResult> VerifyEffectiveAuthorizationAsync(
        BiActorContext actor,
        string bearerToken,
        CancellationToken cancellationToken);
}
