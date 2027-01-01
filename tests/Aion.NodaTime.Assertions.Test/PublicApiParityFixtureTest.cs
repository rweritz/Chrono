using global::NodaTime;
using static Aion.NodaTime.Assertions.Test.PublicApiParity;

namespace Aion.NodaTime.Assertions.Test;

public sealed class PublicApiParityFixtureTest
{
    [Fact]
    public void RequiresCounterpartsThroughPublicDependenciesButNotPrivateImplementation()
    {
        var differences = Compare(new ApiPair(
            [typeof(Observation), typeof(Envelope), typeof(ObservationIndex), typeof(SharedOption)],
            [typeof(NodaObservation), typeof(NodaOnly)]));

        Assert.Equal(4, differences.Count);
        Assert.Contains(new Difference(Side.Native, typeof(Envelope).FullName!), differences);
        Assert.Contains(new Difference(Side.Native, typeof(ObservationIndex).FullName!), differences);
        Assert.Contains(new Difference(Side.NodaTime, $"{typeof(PublicApiParityFixtureTest).FullName}+Only"), differences);
        Assert.Contains(differences, difference => difference.Side == Side.NodaTime
            && difference.Type == typeof(Observation).FullName
            && difference.Signature!.StartsWith("interface: System.IComparable`1<", StringComparison.Ordinal));
    }

    [Fact]
    public void ReportsTypeAndMethodConstraintNullability()
    {
        var differences = Compare(new ApiPair([typeof(Constraints<>)], [typeof(NodaConstraints<>)]));

        Assert.Equal(4, differences.Count);
        Assert.Equal(2, differences.Count(difference => difference.Signature!.StartsWith("type:")));
        Assert.Equal(2, differences.Count(difference => difference.Signature!.Contains("Accept")));
    }

    [Fact]
    public void ReportsStaleExceptionsWithoutSuppressingNewOverloads()
    {
        var type = typeof(ExceptionSurface).FullName!;
        var differences = Compare(new ApiPair([typeof(ExceptionSurface)], [typeof(NodaExceptionSurface)]));

        var errors = Check(differences,
        [
            new(new(Side.Native, type, "Legacy() -> System.Void"), "Intentionally native"),
            new(new(Side.Native, type, "Kept() -> System.Void"), "Now supported on both sides")
        ]);

        Assert.Equal(2, errors.Count);
        Assert.Contains($"Unlisted difference: Native: {type} :: Legacy(count: System.Int32) -> System.Void", errors);
        Assert.Contains($"Stale exception: Native: {type} :: Kept() -> System.Void (Now supported on both sides)", errors);
    }

    [Fact]
    public void ComparesNamedCallsAndNonNullDefaultsButAcceptsNullDefaultOverloads()
    {
        var differences = Compare(new ApiPair([typeof(CallOptions)], [typeof(NodaCallOptions)]));

        Assert.Equal(8, differences.Count);
        Assert.DoesNotContain(differences, difference => difference.Signature!.Contains("RollUp"));
        Assert.Contains(differences, difference => difference.Side == Side.Native
            && difference.Signature!.Contains("interval:"));
        Assert.Contains(differences, difference => difference.Side == Side.NodaTime
            && difference.Signature!.Contains("count:"));
        Assert.Contains(differences, difference => difference.Side == Side.Native
            && difference.Signature!.Contains("count = 1"));
        Assert.Contains(differences, difference => difference.Side == Side.NodaTime
            && difference.Signature!.Contains("count = 2"));
        Assert.Contains(differences, difference => difference.Side == Side.Native
            && difference.Signature!.Contains("Pick") && difference.Signature.Contains("name:"));
        Assert.Contains(differences, difference => difference.Side == Side.NodaTime
            && difference.Signature!.Contains("Pick") && difference.Signature.Contains("name:"));
    }

    public static class CallOptions
    {
        public static void RollUp(DateTimeOffset start) { }
        public static void RollUp(DateTimeOffset start, TimeZoneInfo? zone) { }
        public static void Add(DateTimeOffset start, int interval) { }
        public static void Count(DateTimeOffset start, int count = 1) { }
        public static void Pick(DateTimeOffset start, string name, TimeZoneInfo? zone = null) { }
    }

    public static class NodaCallOptions
    {
        public static void RollUp(Instant start, DateTimeZone? zone = null) { }
        public static void Add(Instant start, int count) { }
        public static void Count(Instant start, int count = 2) { }
        public static void Pick(Instant start, string? name, DateTimeZone? zone = null) { }
    }

    public sealed class Observation
    {
        public DateTimeOffset Timestamp { get; }
    }

    internal interface INodaObservation
    {
        Instant Timestamp { get; }
    }

    public sealed class NodaObservation : INodaObservation, IComparable<NodaObservation>
    {
        public Instant Timestamp { get; }
        int IComparable<NodaObservation>.CompareTo(NodaObservation? other) => 0;
    }

    public sealed class Envelope
    {
        public IEnumerable<Observation[]> Points { get; } = [];
        public ObservationIndex? Index { get; }
    }

    public sealed class ObservationIndex
    {
        public void Add(Envelope envelope) { }
    }

    internal interface IHiddenObservation
    {
        DateTimeOffset HiddenTimestamp { get; }
    }

    public sealed class SharedOption : IHiddenObservation
    {
        DateTimeOffset IHiddenObservation.HiddenTimestamp => default;
        public string Name { get; } = "";
    }

    public sealed class NodaOnly;

    public sealed class Constraints<T> where T : class
    {
        public void Accept<TValue>() where TValue : notnull { }
    }

    public sealed class NodaConstraints<T> where T : class?
    {
        public void Accept<TValue>() { }
    }

    public sealed class ExceptionSurface
    {
        public void Legacy() { }
        public void Legacy(int count) { }
        public void Kept() { }
    }

    public sealed class NodaExceptionSurface
    {
        public void Kept() { }
    }
}
