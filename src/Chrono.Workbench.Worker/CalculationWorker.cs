using Chrono.Workbench.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

internal sealed class CalculationWorker(CalculationRunner runner, ILogger<CalculationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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
