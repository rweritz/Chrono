using static Aion.NodaTime.Testing.Test.PublicApiParity;

namespace Aion.NodaTime.Testing.Test;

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
    public void TimestampPackagesExposeEquivalentPublicApis()
    {
        var core = new ApiPair(typeof(Granularity).Assembly, typeof(NodaTimeSeries<>).Assembly);
        var differences = Compare(
            core,
            new(typeof(Aion.Testing.TimeSeriesAssert).Assembly, typeof(NodaTimeSeriesAssert).Assembly));

        var ambiguousReaders = core.Native.Concat(core.NodaTime)
            .Where(type => type.GetMethods().Any(method => method.Name == "GetPoints"))
            .Select(type => $"{type.FullName} exposes the ambiguous GetPoints reader.");
        var errors = Check(differences, Exceptions).Concat(ambiguousReaders).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }
}
