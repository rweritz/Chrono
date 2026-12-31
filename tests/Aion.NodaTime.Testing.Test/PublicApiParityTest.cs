using static Aion.NodaTime.Testing.Test.PublicApiParity;

namespace Aion.NodaTime.Testing.Test;

public sealed class PublicApiParityTest
{
    private const string UtcPoints = "GetUtcPoints() -> System.Collections.Generic.IEnumerable`1<Aion.TimeSeriesPoint`1<!0>>";
    private const string ZonedPoints = "GetZonedPoints() -> System.Collections.Generic.IEnumerable`1<Aion.ZonedTimeSeriesPoint`1<!0>>";
    private const string UtcReason = "An Instant has no offset to normalize.";
    private const string ZonedReason = "Native points already carry the local offset.";
    private const string FormulaReason = "Supplies data to Aion.Formulas, which has no Instant API.";

    private static readonly AllowedDifference[] Exceptions =
    [
        new(new(Side.Native, "Aion.IReadOnlyTimeSeries`1", UtcPoints), UtcReason),
        new(new(Side.Native, "Aion.TimeSeries`1", UtcPoints), UtcReason),
        new(new(Side.Native, "Aion.TimeSeries`2", UtcPoints), UtcReason),
        new(new(Side.NodaTime, "Aion.IReadOnlyTimeSeries`1", ZonedPoints), ZonedReason),
        new(new(Side.NodaTime, "Aion.TimeSeries`1", ZonedPoints), ZonedReason),
        new(new(Side.NodaTime, "Aion.TimeSeries`2", ZonedPoints), ZonedReason),
        new(new(Side.NodaTime, "Aion.ZonedTimeSeriesPoint`1"), "Result of GetZonedPoints."),
        new(new(Side.NodaTime, "Aion.TimeSeriesInterop"), "Conversion lives in the companion package because Aion does not know NodaTime."),
        new(new(Side.Native, "Aion.AggregationPlan"), "Both APIs use the same plan type."),
        new(new(Side.Native, "Aion.ISeriesDataSource`1"), FormulaReason),
        new(new(Side.Native, "Aion.ISeriesDataLookup`1"), FormulaReason),
        new(new(Side.Native, "Aion.SeriesBatch`1"), FormulaReason)
    ];

    [Fact]
    public void TimestampPackagesExposeEquivalentPublicApis()
    {
        var differences = Compare(
            new(typeof(Granularity).Assembly, typeof(NodaTimeSeries<>).Assembly),
            new(typeof(Aion.Testing.TimeSeriesAssert).Assembly, typeof(NodaTimeSeriesAssert).Assembly));

        var errors = Check(differences, Exceptions);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }
}
