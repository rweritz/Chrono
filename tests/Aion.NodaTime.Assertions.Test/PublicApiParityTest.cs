using static Aion.NodaTime.Assertions.Test.PublicApiParity;

namespace Aion.NodaTime.Assertions.Test;

public sealed class PublicApiParityTest
{
    private const string FormulaReason = "Supplies data to Aion.Formulas, which has no Instant API.";

    private static readonly AllowedDifference[] Exceptions =
    [
        new(new(Side.NodaTime, "Aion.TimeSeriesInterop"), "Conversion lives in the companion package because Aion does not know NodaTime."),
        new(new(Side.Native, "Aion.AggregationPlan"), "Both APIs use the same plan type."),
        new(new(Side.Native, "Aion.ISeriesDataSource`1"), FormulaReason),
        new(new(Side.Native, "Aion.ISeriesDataLookup`1"), FormulaReason),
        new(new(Side.Native, "Aion.SeriesBatch`1"), FormulaReason)
    ];

    [Fact]
    public void SeriesRequireExplicitPointReaders()
    {
        Type[] contracts = [typeof(IReadOnlyTimeSeries<>), typeof(TimeSeries<>), typeof(TimeSeries<,>),
            typeof(IReadOnlyNodaTimeSeries<>), typeof(NodaTimeSeries<>), typeof(NodaTimeSeries<,>)];
        foreach (var contract in contracts)
        {
            Assert.DoesNotContain(contract.GetMethods(), method => method.Name is "GetPoints" or "GetEnumerator");
            Assert.DoesNotContain(typeof(System.Collections.IEnumerable), contract.GetInterfaces());
        }
    }

    [Fact]
    public void TimestampPackagesExposeEquivalentPublicApis()
    {
        var differences = Compare(
            new(typeof(Granularity).Assembly, typeof(NodaTimeSeries<>).Assembly),
            new(typeof(Aion.Assertions.TimeSeriesAssert).Assembly, typeof(NodaTimeSeriesAssert).Assembly));

        var errors = Check(differences, Exceptions);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }
}
