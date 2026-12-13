using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using Chrono.Workbench.Worker;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed partial class FormulaApiTest
{
    [Fact]
    public async Task WorkerResumesDefinitionTraceWithoutRecordingExpressionOrMeasurement()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CalculationTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        var metrics = new ConcurrentQueue<(string Name, string Labels)>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, self) =>
        {
            if (instrument.Meter.Name == CalculationTelemetry.Name)
                self.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
            metrics.Enqueue((instrument.Name, string.Join(",", tags.ToArray()))));
        meter.Start();

        var a = await ImportAsync("Load", "2024-01-01T00:00:00Z,918274.625");
        var b = await ImportAsync("Night", "2024-01-02T00:00:00Z,1");
        string expression = $"{a.FormulaName} - {b.FormulaName}";
        var pending = await CreateAsync("private_formula", expression);
        (await Client.GetStringAsync("/api/v1/health")).Should().Be("Healthy");
        (await Client.GetFromJsonAsync<Status>(pending.StatusUrl))!.Freshness.Should().Be("Recalculating");

        await using var worker = WorkerHost.Build(["--ConnectionStrings:workbench=" + _fixture.TestConnection,
            "--urls=http://127.0.0.1:0"]);
        var logs = new WorkerLogs();
        worker.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        await worker.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(worker.Urls.Single()) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!spans.Any(span => span.OperationName == "calculation.run" &&
                   span.GetTagItem("chrono.series.id") as string == pending.SeriesId.ToString()))
            await Task.Delay(50, timeout.Token);

        var failed = (await Client.GetFromJsonAsync<CalculationStatus>(pending.StatusUrl))!;
        failed.Freshness.Should().Be("Failed");
        (await http.GetStringAsync("/health")).Should().Be("Healthy");
        (await Client.GetStringAsync("/api/v1/health")).Should().Be("Healthy");
        var trigger = spans.Single(span => span.OperationName == "calculation.definition" &&
            span.GetTagItem("chrono.series.id") as string == pending.SeriesId.ToString());
        var trace = spans.Where(span => span.TraceId == trigger.TraceId).ToArray();
        var run = trace.Single(span => span.OperationName == "calculation.run");
        run.ParentSpanId.Should().Be(trigger.SpanId);
        run.GetTagItem("chrono.revision.id").Should().Be(pending.DesiredFormulaRevisionId.ToString());
        run.GetTagItem("chrono.attempt.id").Should().Be(failed.AttemptId.ToString());
        run.GetTagItem("chrono.outcome").Should().Be("Failed");
        (run.GetTagItem("chrono.inputs") as string).Should().Contain(a.CurrentVersionId.ToString()!)
            .And.Contain(b.CurrentVersionId.ToString()!);
        trace.Select(span => span.OperationName).Should().Contain(["calculation.stage", "calculation.publish"]);
        metrics.Should().Contain(m => m.Name == "chrono.calculation.failures" && m.Labels.Contains("Formula"));
        metrics.Should().OnlyContain(m => !m.Labels.Contains(pending.SeriesId.ToString()));
        var diagnostics = string.Join("\n", logs.Messages.Concat(trace.SelectMany(span => span.Tags.Select(t => t.Value))));
        diagnostics.Should().Contain(failed.AttemptId.ToString()!).And.NotContain(a.FormulaName)
            .And.NotContain("918274.625");
        await worker.StopAsync();
        (await Client.GetFromJsonAsync<Status>(pending.StatusUrl))!.Freshness.Should().Be("Failed");
        (await Client.GetStringAsync("/api/v1/health")).Should().Be("Healthy");

        // Supply the missing timestamp while the worker is down. Its replacement
        // must resume the source publication's trace and bind the new version.
        Guid version = await SourceVersion.PublishAsync(Client, a.Id, a.CurrentVersionId!.Value,
            "Append", "2024-01-02T00:00:00Z,2");
        (await RunAsync()).Should().BeTrue();
        var source = spans.Single(span => span.OperationName == "source.publish" &&
            span.GetTagItem("chrono.version.id") as string == version.ToString());
        var recovered = spans.Single(span => span.OperationName == "calculation.run" &&
            span.ParentSpanId == source.SpanId);
        recovered.TraceId.Should().Be(source.TraceId);
        recovered.GetTagItem("chrono.outcome").Should().Be("Published");
        (recovered.GetTagItem("chrono.inputs") as string).Should().Contain(version.ToString());
    }

    [Fact]
    public async Task DatabaseOutageFailsBothReadinessChecksButLeavesProcessesAlive()
    {
        await using var worker = WorkerHost.Build(["--ConnectionStrings:workbench=" + _fixture.TestConnection,
            "--urls=http://127.0.0.1:0"]);
        await worker.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(worker.Urls.Single()) };
        try
        {
            await _fixture.SetAvailableAsync(false);
            (await http.GetStringAsync("/alive")).Should().Be("Healthy");
            (await Client.GetStringAsync("/api/v1/alive")).Should().Be("Healthy");
            using var workerHealth = await http.GetAsync("/health");
            using var apiHealth = await Client.GetAsync("/api/v1/health");
            foreach (var response in new[] { workerHealth, apiHealth })
            {
                response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
                (await response.Content.ReadAsStringAsync()).Should().Be("Unhealthy");
            }
        }
        finally
        {
            await _fixture.SetAvailableAsync(true);
            await worker.StopAsync();
        }
    }

    [Fact]
    public async Task StalledEligibleQueueFailsSchedulerHealthButAnUpstreamWaitDoesNot()
    {
        var a = await ImportAsync("Load");
        await CreateAsync("first", a.FormulaName);
        await CreateAsync("second", "first");
        var clock = new SchedulerClock();
        var progress = new WorkerProgress(clock, NullLogger<WorkerProgress>.Instance);
        await progress.SampleAsync(Database, default);
        await using var age = Database.CreateCommand("UPDATE calculation_signal SET changed_at = now() - interval '2 minutes'");
        await age.ExecuteNonQueryAsync();
        clock.Advance();
        await progress.SampleAsync(Database, default);
        (await progress.CheckHealthAsync(new(), default)).Status.Should().Be(HealthStatus.Unhealthy);
        (await RunAsync()).Should().BeTrue();
        await progress.SampleAsync(Database, default);
        (await progress.CheckHealthAsync(new(), default)).Status.Should().Be(HealthStatus.Healthy);
        clock.Advance();
        (await progress.CheckHealthAsync(new(), default)).Status.Should().Be(HealthStatus.Unhealthy);
    }

    private sealed class SchedulerClock : TimeProvider
    {
        private long _time;
        public override long GetTimestamp() => _time;
        public void Advance() => _time += 120 * TimestampFrequency;
    }

    private sealed class WorkerLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> formatter) => Messages.Enqueue(formatter(state, error));
        public void Dispose() { }
    }
}
