using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace Aion.PostgreSQL.Benchmark;

internal static class BenchmarkVerification
{
    public static async Task RunAsync()
    {
        foreach (var layout in new[] { SeriesStorage.Chunks, SeriesStorage.Points })
        {
            var benchmark = new StorageBenchmarks { Layout = layout };
            try
            {
                benchmark.Setup();
                benchmark.ResetBulkSave();
                Require(await benchmark.FullRead() is null, "Bulk save must start without a stored series.");
                await benchmark.BulkSave();
                await using var context = benchmark.CreateContext();
                var header = await context.Set<SeriesHeader>().SingleAsync();
                Require(header.Storage == layout, "Bulk save did not select the requested layout.");

                var full = await benchmark.FullRead();
                Require(full is { Count: 12_384, Granularity: Granularity.FiveMinutes },
                    "Full read did not preserve the complete five-minute grid's observations.");
                Require(full!.TryGetValue(DateTimeOffset.UnixEpoch, out var zero) && zero == 0
                    && !full.TryGetValue(DateTimeOffset.UnixEpoch.AddMinutes(5), out _),
                    "Full read must distinguish a stored zero from a gap.");

                var range = await benchmark.RangeRead();
                Require(range is { Count: 216 }, "One-day range must contain 216 observations.");
                Require(range!.MinDate == DateTimeOffset.UnixEpoch.AddDays(3)
                    && range.MaxDate == DateTimeOffset.UnixEpoch.AddDays(4).AddMinutes(-5)
                    && !range.TryGetValue(DateTimeOffset.UnixEpoch.AddDays(4), out _),
                    "The one-day range must include its start and exclude its end.");

                var correctedAt = DateTimeOffset.UnixEpoch.AddDays(3);
                Require(range.TryGetValue(correctedAt, out var original) && original != -1,
                    "The correction must target an existing observation with a different value.");
                await benchmark.SinglePointUpdate();
                var corrected = await benchmark.FullRead();
                Require(corrected is { Count: 12_384 }
                    && corrected.TryGetValue(correctedAt, out var value) && value == -1,
                    "The correction must replace one value without adding an observation.");
                benchmark.ResetWrites();
                var reset = await benchmark.FullRead();
                Require(reset is { Count: 12_384 }
                    && reset.TryGetValue(correctedAt, out var restored) && restored == original,
                    "Reset must restore the original observation.");

                var appendStart = DateTimeOffset.UnixEpoch.AddMinutes(82_560);
                Require(reset!.MaxDate == appendStart.AddMinutes(-5), "Appends must follow the original end.");
                await benchmark.RepeatedAppends();
                var appended = await benchmark.FullRead();
                Require(appended is { Count: 12_448 }, "The append batch must add exactly 64 observations.");
                for (var i = 0; i < 64; i++)
                {
                    Require(appended!.TryGetValue(appendStart.AddMinutes(5 * i), out var appendedValue)
                        && appendedValue == i, "Each append must persist at its next five-minute slot.");
                }
                benchmark.ResetWrites();
                var afterAppendReset = await benchmark.FullRead();
                Require(afterAppendReset is { Count: 12_384 }
                    && afterAppendReset.MaxDate == appendStart.AddMinutes(-5),
                    "Reset must remove all appended observations before the next batch.");
                Console.WriteLine($"{layout}: all five workloads verified.");
            }
            finally
            {
                benchmark.Cleanup();
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
