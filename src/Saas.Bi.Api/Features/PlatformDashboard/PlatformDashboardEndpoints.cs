using Microsoft.AspNetCore.Mvc;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Features.PlatformDashboard;

internal static class PlatformDashboardEndpoints
{
    public static IEndpointRouteBuilder MapPlatformDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/v1/bi/platform/dashboard", GetPlatformDashboardAsync)
            .RequireAuthorization(BiAuthPolicies.SuperAdmin)
            .WithName("GetPlatformDashboard");

        return endpoints;
    }

    private static async Task<IResult> GetPlatformDashboardAsync(
        HttpContext httpContext,
        PlatformDashboardService service,
        CancellationToken cancellationToken)
    {
        if (!TryReadPeriodQuery(httpContext.Request.Query, out var period, out var errorCode))
        {
            return Results.Problem(
                title: "Invalid dashboard period.",
                detail: errorCode,
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!httpContext.TryGetBiActorContext(out var actor)
            || actor is null
            || !httpContext.TryExtractBearerToken(out var bearerToken))
        {
            return Results.Problem(
                title: "Unauthorized.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await service.GetDashboardAsync(actor, bearerToken, period, cancellationToken);
        if (result.IsAuthorized && result.Response is not null)
        {
            return Results.Ok(result.Response);
        }

        return MapFailure(result);
    }

    private static bool TryReadPeriodQuery(
        IQueryCollection query,
        out DashboardPeriod? period,
        out string? errorCode)
    {
        period = null;
        errorCode = null;

        var fromValues = query["fromDateGmt6"];
        var toValues = query["toDateGmt6"];
        if (fromValues.Count > 1 || toValues.Count > 1)
        {
            errorCode = BiErrorCodes.InvalidPeriodRange;
            return false;
        }

        var fromRaw = fromValues.Count == 1 ? fromValues[0] : null;
        var toRaw = toValues.Count == 1 ? toValues[0] : null;

        return DashboardPeriod.TryParse(fromRaw, toRaw, out period, out errorCode);
    }

    private static IResult MapFailure(PlatformDashboardQueryResult result) =>
        result.AuthorizationOutcome switch
        {
            EffectiveAuthorizationOutcome.Unauthenticated => Results.Problem(
                title: "Unauthorized.",
                detail: result.ErrorCode,
                statusCode: StatusCodes.Status401Unauthorized),
            EffectiveAuthorizationOutcome.Forbidden => Results.Problem(
                title: "Forbidden.",
                detail: result.ErrorCode,
                statusCode: StatusCodes.Status403Forbidden),
            _ => Results.Problem(
                title: "Service Unavailable.",
                detail: result.ErrorCode,
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
}
