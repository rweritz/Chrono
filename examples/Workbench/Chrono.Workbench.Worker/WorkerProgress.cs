using Chrono.Workbench.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Chrono.Workbench.Worker;

public sealed class WorkerProgress(TimeProvider clock, ILogger<WorkerProgress> logger) : IHealthCheck
{
    private static readonly System.Diagnostics.Metrics.Gauge<int> Depth =
        CalculationTelemetry.Metrics.CreateGauge<int>("chrono.queue.depth");
    private static readonly System.Diagnostics.Metrics.Gauge<double> Oldest =
        CalculationTelemetry.Metrics.CreateGauge<double>("chrono.queue.oldest_eligible", "s");
    private Dictionary<Guid, (Guid Revision, string State)> _previous = [];
    private long _lastCompletion = clock.GetTimestamp();
    private long _lastSample = clock.GetTimestamp();
    private volatile bool _stalled;
    private volatile bool _started;

    public void Completed() => Interlocked.Exchange(ref _lastCompletion, clock.GetTimestamp());

    public async Task SampleAsync(NpgsqlDataSource database, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT c.series_id, c.formula_revision_id,
                   CASE WHEN NOT c.ready THEN 'Waiting'
                        WHEN c.next_retry_at > now() THEN 'Backoff'
                        ELSE 'Queued' END,
                   now() - greatest(s.changed_at, c.next_retry_at), s.trace_parent
            FROM calculation_state c LEFT JOIN calculation_signal s ON s.series_id = c.series_id
            WHERE c.freshness IN ('Stale', 'Recalculating')
              AND NOT EXISTS (SELECT FROM publication_attempt a
                              WHERE a.series_id = c.series_id AND a.status = 'Running')
            """);
        await using var reader = await query.ExecuteReaderAsync(token);
        var current = new Dictionary<Guid, (Guid, string)>();
        int depth = 0;
        double oldest = 0;
        while (await reader.ReadAsync(token))
        {
            Guid series = reader.GetGuid(0), revision = reader.GetGuid(1);
            string state = reader.GetString(2);
            if (state == "Queued")
            {
                depth++;
                if (!reader.IsDBNull(3))
                    oldest = Math.Max(oldest, reader.GetTimeSpan(3).TotalSeconds);
            }
            current.Add(series, (revision, state));
            if (_previous.TryGetValue(series, out var previous) && previous == (revision, state))
                continue;
            using var check = CalculationTelemetry.Resume("calculation.schedule",
                reader.IsDBNull(4) ? null : reader.GetString(4));
            check?.SetTag("chrono.series.id", series.ToString()).SetTag("chrono.revision.id", revision.ToString())
                .SetTag("chrono.state", state);
            logger.LogInformation("{State} series {SeriesId} revision {RevisionId}", state, series, revision);
        }
        _previous = current;
        Depth.Record(depth);
        Oldest.Record(oldest);
        if (depth == 0)
            Completed();
        bool stalled = oldest >= 60 && clock.GetElapsedTime(Interlocked.Read(ref _lastCompletion)).TotalSeconds >= 60;
        if (stalled && !_stalled)
            logger.LogWarning("No progress on {Depth} eligible calculations, oldest eligible wait {Seconds}s", depth, oldest);
        _stalled = stalled;
        Interlocked.Exchange(ref _lastSample, clock.GetTimestamp());
        _started = true;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        Task.FromResult(!_started || clock.GetElapsedTime(Interlocked.Read(ref _lastSample)).TotalSeconds > 45
            ? HealthCheckResult.Unhealthy("Scheduler heartbeat unavailable.")
            : _stalled ? HealthCheckResult.Unhealthy("Eligible queue stalled.") : HealthCheckResult.Healthy());
}
