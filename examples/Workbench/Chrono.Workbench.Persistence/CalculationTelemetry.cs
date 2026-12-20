using System.Diagnostics;
using System.Diagnostics.Metrics;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public static class CalculationTelemetry
{
    public const string Name = "Chrono.Workbench";
    public static readonly ActivitySource Traces = new(Name);
    public static readonly Meter Metrics = new(Name);
    internal static readonly Histogram<double> Duration = Metrics.CreateHistogram<double>("chrono.calculation.duration", "s");
    internal static readonly Counter<long> Completed = Metrics.CreateCounter<long>("chrono.calculation.attempts");
    internal static readonly Counter<long> Failures = Metrics.CreateCounter<long>("chrono.calculation.failures");
    internal static readonly Counter<long> Retries = Metrics.CreateCounter<long>("chrono.calculation.retries");

    internal static string? TraceParent =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;

    public static Activity? Resume(string name, string? traceParent, DateTimeOffset start = default)
    {
        ActivityContext.TryParse(traceParent, null, isRemote: true, out var parent);
        return Traces.StartActivity(name, ActivityKind.Consumer, parent, startTime: start);
    }

    // Run inside the existing workspace transaction. A revision or explicit
    // retry wakes that series. Publication wakes its direct dependents.
    internal static async Task SignalAsync(NpgsqlConnection connection, Guid seriesId, bool definition,
        CancellationToken token)
    {
        await using var signal = new NpgsqlCommand("""
            INSERT INTO calculation_signal (series_id, trace_parent)
            SELECT s.id, $2 FROM time_series s
            WHERE CASE WHEN $3 THEN s.id = $1 ELSE EXISTS (
                SELECT FROM formula_dependency d
                WHERE d.formula_revision_id = s.desired_formula_revision_id AND d.input_series_id = $1
            ) END
            ON CONFLICT (series_id) DO UPDATE SET trace_parent = excluded.trace_parent,
                changed_at = excluded.changed_at
            """, connection);
        signal.Parameters.AddWithValue(seriesId);
        signal.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)TraceParent ?? DBNull.Value);
        signal.Parameters.AddWithValue(definition);
        int affected = await signal.ExecuteNonQueryAsync(token);
        Activity.Current?.SetTag("chrono.targets", affected);
    }
}
