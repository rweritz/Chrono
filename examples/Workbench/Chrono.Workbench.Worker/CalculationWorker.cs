using Chrono.Workbench.Persistence;
using Npgsql;

namespace Chrono.Workbench.Worker;

internal sealed class CalculationWorker(CalculationRunner runner, WorkerProgress progress, NpgsqlDataSource database,
    ILogger<CalculationWorker> logger) : BackgroundService
{
    private static readonly System.Diagnostics.Metrics.Counter<long> Expired =
        CalculationTelemetry.Metrics.CreateCounter<long>("chrono.leases.expired");
    private static readonly System.Diagnostics.Metrics.Counter<long> Cleanup =
        CalculationTelemetry.Metrics.CreateCounter<long>("chrono.cleanup.runs");
    private static readonly System.Diagnostics.Metrics.Counter<long> Removed =
        CalculationTelemetry.Metrics.CreateCounter<long>("chrono.cleanup.payloads");
    private int _cleanupFailures;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Calculation worker starting");
        try
        {
            await ReconcileAsync(stoppingToken);
            await Task.WhenAll(MaintainAsync(stoppingToken), RunLoopAsync(stoppingToken), RunLoopAsync(stoppingToken));
        }
        finally
        {
            logger.LogInformation("Calculation worker stopped");
        }
    }

    private async Task MaintainAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(token))
            await ReconcileAsync(token);
    }

    private async Task ReconcileAsync(CancellationToken token)
    {
        using var activity = CalculationTelemetry.Traces.StartActivity("worker.reconcile");
        try
        {
            var result = await runner.ReconcileAsync(token);
            _cleanupFailures = 0;
            foreach (var id in result.ExpiredAttempts)
                logger.LogWarning("Expired lease on attempt {AttemptId}", id);
            Expired.Add(result.ExpiredAttempts.Length);
            Removed.Add(result.RemovedPayloads);
            Cleanup.Add(1, new KeyValuePair<string, object?>("outcome", "Succeeded"));
            logger.LogInformation("Reconciled {Expired} expired leases, removed {Removed} candidates",
                result.ExpiredAttempts.Length, result.RemovedPayloads);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Cleanup.Add(1, new KeyValuePair<string, object?>("outcome", "Failed"));
            logger.Log(_cleanupFailures++ == 0 ? LogLevel.Information : LogLevel.Warning,
                "Reconciliation failed {ConsecutiveFailures} consecutive times ({Reason})", _cleanupFailures, ex.GetType().Name);
        }

        try
        {
            await progress.SampleAsync(database, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Scheduling probe failed ({Reason})", ex.GetType().Name);
        }
    }

    // Poll independently so a slow branch cannot hold up the next ready target.
    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await runner.RunOnceAsync(stoppingToken))
                {
                    progress.Completed();
                    continue;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Calculation worker iteration failed ({Reason})", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
        }
    }
}
