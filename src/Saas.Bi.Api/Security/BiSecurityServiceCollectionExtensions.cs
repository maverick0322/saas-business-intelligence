using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Saas.Bi.Api.Security;

public static class BiAuthPolicies
{
    public const string SuperAdmin = "BiSuperAdmin";
    public const string AdminClinica = "BiAdminClinica";
}

internal static class BiSecurityServiceCollectionExtensions
{
    public static IServiceCollection AddBiSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var signingKey = JwtPublicKeyLoader.Load(configuration);

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services
            .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(options => ConfigureJwtBearer(options, signingKey));

        services.AddAuthorizationBuilder()
            .AddPolicy(BiAuthPolicies.SuperAdmin, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    BiActorContext.TryCreateFromPrincipal(context.User, out var actor)
                    && actor is not null
                    && actor.IsSuperAdmin))
            .AddPolicy(BiAuthPolicies.AdminClinica, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    BiActorContext.TryCreateFromPrincipal(context.User, out var actor)
                    && actor is not null
                    && actor.IsAdminClinica));

        return services;
    }

    private static void ConfigureJwtBearer(JwtBearerOptions options, RsaSecurityKey signingKey)
    {
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.UseSecurityTokenValidators = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = JwtClaimsValidator.ExpectedIssuer,
            ValidateAudience = true,
            ValidAudience = JwtClaimsValidator.ExpectedAudience,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            RequireSignedTokens = true,
            ValidAlgorithms = [JwtClaimsValidator.ExpectedAlgorithm],
            ValidTypes = [JwtClaimsValidator.ExpectedType],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            RoleClaimType = "role",
            NameClaimType = "sub"
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (!JwtClaimsValidator.IsValid(context.SecurityToken)
                    || !BiActorContext.TryCreateFromPrincipal(context.Principal, out var actor)
                    || actor is null)
                {
                    context.Fail("Invalid identity claims.");
                    return Task.CompletedTask;
                }

                context.HttpContext.SetBiActorContext(actor);
                return Task.CompletedTask;
            }
        };
    }
}
