using Chrono.Workbench.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

internal sealed class CalculationWorker(CalculationRunner runner, ILogger<CalculationWorker> logger) : BackgroundService
{
    // Keep independently polling slots so a slow branch cannot hold up the
    // next ready target. Workers serialize claims and stage results concurrently.
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(RunLoopAsync(stoppingToken), RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await runner.RunOnceAsync(stoppingToken))
                    continue;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Calculation worker iteration failed ({Reason})", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
        }
    }
}
