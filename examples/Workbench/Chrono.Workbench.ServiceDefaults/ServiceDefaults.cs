using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Chrono.Workbench.ServiceDefaults;

public static class ServiceDefaults
{
    public static void AddServiceDefaults(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks().AddCheck("process", () => HealthCheckResult.Healthy(), ["live"]);
        builder.Logging.AddOpenTelemetry(options => options.IncludeScopes = true);
        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter("System.Runtime", "Npgsql", "Chrono.Workbench"))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = request => !request.Request.Path.Value!.EndsWith("/health", StringComparison.Ordinal)
                        && !request.Request.Path.Value.EndsWith("/alive", StringComparison.Ordinal))
                .AddSource("Npgsql", "Chrono.Workbench"));

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }
    }

    public static IHealthChecksBuilder AddDatabaseReadiness<T>(this IServiceCollection services)
        where T : DbDataSource =>
        services.AddHealthChecks().AddCheck<DatabaseReadiness<T>>("postgres", timeout: TimeSpan.FromSeconds(5));

    public static void MapServiceHealth(this WebApplication app, string prefix = "")
    {
        app.MapHealthChecks(prefix + "/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
        app.MapHealthChecks(prefix + "/health");
    }

    private sealed class DatabaseReadiness<T>(T database) : IHealthCheck where T : DbDataSource
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken token)
        {
            try
            {
                await using var query = database.CreateCommand("SELECT 1");
                await query.ExecuteScalarAsync(token);
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex) when (ex is DbException or TimeoutException or OperationCanceledException)
            {
                // A failed probe must not expose connection details or provider errors.
                return HealthCheckResult.Unhealthy("PostgreSQL unavailable.");
            }
        }
    }
}
