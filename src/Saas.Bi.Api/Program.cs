using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Features.ClinicDashboard;
using Saas.Bi.Api.Features.PlatformDashboard;
using Saas.Bi.Api.Integrations;
using Saas.Bi.Api.Security;

var builder = WebApplication.CreateBuilder(args);

var biApiOptions = new BiApiOptions();
builder.Configuration.GetSection(BiApiOptions.SectionName).Bind(biApiOptions);

builder.Services.AddProblemDetails();

builder.Services
    .AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("Process is running."), tags: ["live", "ready"]);

if (biApiOptions.Enabled)
{
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddBiSecurity(builder.Configuration);
    builder.Services.AddBiIntegrations(builder.Configuration);
    builder.Services.AddScoped<BiDashboardCoordinator>();
    builder.Services.AddScoped<PlatformDashboardService>();
    builder.Services.AddScoped<ClinicDashboardService>();
}

var app = builder.Build();

app.UseExceptionHandler();

if (biApiOptions.Enabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapPlatformDashboardEndpoints();
    app.MapClinicDashboardEndpoints();
}

// Technical probes report process availability only ("process-only").
// They do not verify connectivity to the six provider services (Platform, Identity, Agenda, Documents, Clinical, Billing).
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = (context, report) => WriteHealthResponseAsync(context, report, probe: "live", scope: "process-only")
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = (context, report) => WriteHealthResponseAsync(context, report, probe: "ready", scope: "process-only")
}).AllowAnonymous();

app.Logger.LogInformation(
    "Saas.Bi.Api initialized (Environment={EnvironmentName}, HealthScope={HealthScope}, BiApiEnabled={BiApiEnabled}).",
    app.Environment.EnvironmentName,
    "process-only",
    biApiOptions.Enabled);

await app.RunAsync();

static Task WriteHealthResponseAsync(HttpContext context, HealthReport report, string probe, string scope)
{
    context.Response.ContentType = "application/json; charset=utf-8";

    var payload = new
    {
        status = report.Status.ToString(),
        service = "saas-business-intelligence",
        probe,
        scope
    };

    return context.Response.WriteAsync(JsonSerializer.Serialize(payload), context.RequestAborted);
}

public partial class Program;
