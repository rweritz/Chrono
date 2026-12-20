using Chrono.Workbench.Persistence;
using Npgsql;

namespace Chrono.Workbench.Api;

// Workbench V1 has one API. The database is the queue, including after a restart.
internal sealed class ImportPublisher(NpgsqlDataSource database, SourcePublication publication, ILogger<ImportPublisher> logger) : BackgroundService
{
    private readonly SourceImports _imports = new(database);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await _imports.RecoverAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (await publication.NextAsync(stoppingToken) is Guid attemptId)
                {
                    try
                    {
                        await publication.PublishAsync(attemptId, stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Publication {AttemptId} failed ({Reason})", attemptId, ex.GetType().Name);
                        await _imports.FailAsync(attemptId, "Could not publish the complete series. Import the file again.");
                    }
                }
            }
            catch (NpgsqlException ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Import queue unavailable ({Reason})", ex.SqlState);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
        }
    }
}
