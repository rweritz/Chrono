using FluentAssertions;
using System.Reflection;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesAggregationRoutingTest
{
    [Fact]
    public void AggregationSpecializationApis_ShouldExposeMajorTargetFamilies()
    {
        var methods = typeof(TimeSeriesAggregation)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.Name.StartsWith("Try", StringComparison.Ordinal))
            .ToList();

        methods.Should().Contain(method => HasAggregateSpecializationSignature(method, "TryAggregateAsSlotTimeSeries",
            typeof(SlotTimeSeries<>)));
        methods.Should().Contain(method => HasAggregateSpecializationSignature(method, "TryAggregateAsBoundedStepwiseTimeSeries",
            typeof(StepwiseTimeSeries<>)));
        methods.Should().Contain(method => HasResampleSpecializationSignature(method, "TryResampleAsSlotTimeSeries",
            typeof(SlotTimeSeries<>)));
        methods.Should().Contain(method => HasResampleSpecializationSignature(method, "TryResampleAsBoundedStepwiseTimeSeries",
            typeof(StepwiseTimeSeries<>)));
    }

    [Fact]
    public void TryAggregateAsSlotTimeSeries_ShouldSucceedForSemanticallySparseAggregation()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)source)[start] = 2;
        ((ITimeSeries<int>)source)[start.AddMinutes(5)] = 4;

        var success = TimeSeriesAggregation.TryAggregateAsSlotTimeSeries<int, int, SumAggregator<int>>(
            source,
            Period.Hour,
            out var result);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<SlotTimeSeries<int>>();
        result!.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 6));
    }

    [Fact]
    public void TryAggregateAsSlotTimeSeries_ShouldSucceedForCalendarPeriodSparseAggregation()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new SortedArrayTimeSeries<int>(Period.Month);

        ((ITimeSeries<int>)source)[start] = 2;
        ((ITimeSeries<int>)source)[start.AddMonths(1)] = 4;

        var success = TimeSeriesAggregation.TryAggregateAsSlotTimeSeries<int, int, SumAggregator<int>>(
            source,
            Period.Year,
            out var result);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<SlotTimeSeries<int>>();
        result!.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 6));
    }

    [Fact]
    public void TryAggregateAsBoundedStepwiseTimeSeries_ShouldFailForSparseAggregationSemantics()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)source)[start] = 2;
        ((ITimeSeries<int>)source)[start.AddMinutes(5)] = 4;

        var success = TimeSeriesAggregation.TryAggregateAsBoundedStepwiseTimeSeries<int, int, SumAggregator<int>>(
            source,
            Period.Hour,
            out var result);

        success.Should().BeFalse();
        result.Should().BeNull();
    }

    [Fact]
    public void TryResampleAsSlotTimeSeries_ShouldSucceedForSemanticallySparseExplicitResampling()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)source)[start] = 2;
        ((ITimeSeries<int>)source)[start.AddMinutes(5)] = 4;

        var success = TimeSeriesAggregation.TryResampleAsSlotTimeSeries(source, Period.FiveMinutes, out var result);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<SlotTimeSeries<int>>();
        result!.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 2),
            new TimeSeriesPoint<int>(start.AddMinutes(5), 4));
    }

    [Fact]
    public void TryResampleAsBoundedStepwiseTimeSeries_ShouldSucceedForSemanticallyBoundedStepwiseExplicitResampling()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, start.AddMinutes(10), 2);

        ((ITimeSeries<int>)source)[start.AddMinutes(5)] = 4;

        var success = TimeSeriesAggregation.TryResampleAsBoundedStepwiseTimeSeries(source, Period.FiveMinutes, out var result);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<StepwiseTimeSeries<int>>();
        result!.LogicalRangeStart.Should().Be(start);
        result.LogicalRangeEnd.Should().Be(start.AddMinutes(10));
        result.GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 2),
            new TimeSeriesPoint<int>(start.AddMinutes(5), 4),
            new TimeSeriesPoint<int>(start.AddMinutes(10), 2));
    }

    [Fact]
    public void TryResampleAsSlotTimeSeries_ShouldSucceedForCalendarPeriods()
    {
        var january = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyTimeSeries<int> source = new SortedArrayTimeSeries<int>(Period.Month);

        ((ITimeSeries<int>)source)[january] = 2;
        ((ITimeSeries<int>)source)[january.AddMonths(1)] = 4;

        var success = TimeSeriesAggregation.TryResampleAsSlotTimeSeries(source, Period.Month, out var result);

        success.Should().BeTrue();
        result!.GetPoints().Should().Equal(new TimeSeriesPoint<int>(january, 2), new TimeSeriesPoint<int>(january.AddMonths(1), 4));
    }

    [Fact]
    public void Aggregate_ExactConcreteTypes_ShouldPreserveConcreteFamilies()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var slots = new SlotTimeSeries<int>(Period.FiveMinutes);
        slots[start] = 7;
        slots[start.AddMinutes(30)] = 11;

        var sparse = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        sparse[start] = 13;
        sparse[start.AddMinutes(5)] = 17;

        var stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, start.AddMinutes(55), 1);
        stepwise.SetSegment(start.AddMinutes(30), start.AddHours(1), 2);

        var slotsSum = TimeSeriesAggregation.Sum(slots, Period.Hour);
        var slotsAverage = TimeSeriesAggregation.Average(slots, Period.Hour);
        var slotsMin = TimeSeriesAggregation.Min(slots, Period.Hour);
        var slotsMax = TimeSeriesAggregation.Max(slots, Period.Hour);
        var slotsCount = TimeSeriesAggregation.Count(slots, Period.Hour);
        var sparseSum = TimeSeriesAggregation.Sum(sparse, Period.Hour);
        var sparseAverage = TimeSeriesAggregation.Average(sparse, Period.Hour);
        var sparseMin = TimeSeriesAggregation.Min(sparse, Period.Hour);
        var sparseMax = TimeSeriesAggregation.Max(sparse, Period.Hour);
        var sparseCount = TimeSeriesAggregation.Count(sparse, Period.Hour);
        var stepwiseSum = TimeSeriesAggregation.Sum(stepwise, Period.Hour);
        var stepwiseAverage = TimeSeriesAggregation.Average(stepwise, Period.Hour);
        var stepwiseMin = TimeSeriesAggregation.Min(stepwise, Period.Hour);
        var stepwiseMax = TimeSeriesAggregation.Max(stepwise, Period.Hour);
        var stepwiseCount = TimeSeriesAggregation.Count(stepwise, Period.Hour);

        slotsSum.Should().BeOfType<SlotTimeSeries<int>>();
        slotsSum.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 18));
        slotsAverage.Should().BeOfType<SlotTimeSeries<int>>();
        slotsAverage.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 9));
        slotsMin.Should().BeOfType<SlotTimeSeries<int>>();
        slotsMin.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 7));
        slotsMax.Should().BeOfType<SlotTimeSeries<int>>();
        slotsMax.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 11));
        slotsCount.Should().BeOfType<SlotTimeSeries<int>>();
        slotsCount.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 2));

        sparseSum.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseSum.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 30));
        sparseAverage.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseAverage.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 15));
        sparseMin.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseMin.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 13));
        sparseMax.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseMax.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 17));
        sparseCount.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseCount.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 2));

        stepwiseSum.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseSum.LogicalRangeStart.Should().Be(start);
        stepwiseSum.LogicalRangeEnd.Should().Be(start);
        stepwiseSum.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 18));
        stepwiseAverage.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseAverage.LogicalRangeStart.Should().Be(start);
        stepwiseAverage.LogicalRangeEnd.Should().Be(start);
        stepwiseAverage.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 1));
        stepwiseMin.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseMin.LogicalRangeStart.Should().Be(start);
        stepwiseMin.LogicalRangeEnd.Should().Be(start);
        stepwiseMin.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 1));
        stepwiseMax.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseMax.LogicalRangeStart.Should().Be(start);
        stepwiseMax.LogicalRangeEnd.Should().Be(start);
        stepwiseMax.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 2));

        stepwiseCount.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseCount.LogicalRangeStart.Should().Be(start);
        stepwiseCount.LogicalRangeEnd.Should().Be(start);
        stepwiseCount.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 12));
    }

    [Fact]
    public void Resample_ExactConcreteTypes_ShouldPreserveConcreteFamilies()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var slots = new SlotTimeSeries<int>(Period.FiveMinutes);
        slots[start] = 7;
        slots[start.AddMinutes(5)] = 11;

        var sparse = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        sparse[start] = 13;
        sparse[start.AddMinutes(5)] = 17;

        var stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, start.AddMinutes(5), 19);
        stepwise[start.AddMinutes(5)] = 23;

        TimeSeriesAggregation.Resample(slots, Period.FiveMinutes).Should().BeOfType<SlotTimeSeries<int>>()
            .Which.GetPoints().Should().Equal(slots.GetPoints());
        TimeSeriesAggregation.Resample(sparse, Period.FiveMinutes).Should().BeOfType<SortedArrayTimeSeries<int>>()
            .Which.GetPoints().Should().Equal(sparse.GetPoints());
        TimeSeriesAggregation.Resample(stepwise, Period.FiveMinutes).Should().BeOfType<StepwiseTimeSeries<int>>()
            .Which.GetChangePoints().Should().Equal(stepwise.GetChangePoints());
    }

    [Fact]
    public void SharedContractAggregationAndResampling_ShouldAdvertiseSharedContractsAndUseCanonicalResults()
    {
        FindGenericOverload(nameof(TimeSeriesAggregation.Sum), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Average), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Min), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Max), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Count), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Sum), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Average), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Min), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Max), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Count), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Resample), typeof(IReadOnlySparseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IReadOnlySparseTimeSeries<>));
        FindGenericOverload(nameof(TimeSeriesAggregation.Resample), typeof(IBoundedStepwiseTimeSeries<>)).ReturnType
            .GetGenericTypeDefinition().Should().Be(typeof(IBoundedStepwiseTimeSeries<>));

        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var slots = new SlotTimeSeries<int>(Period.FiveMinutes);
        slots[start] = 2;
        slots[start.AddMinutes(30)] = 4;
        IReadOnlySparseTimeSeries<int> sparse = slots;

        var sparseAggregate = TimeSeriesAggregation.Sum(sparse, Period.Hour);
        var sparseAverage = TimeSeriesAggregation.Average(sparse, Period.Hour);
        var sparseMin = TimeSeriesAggregation.Min(sparse, Period.Hour);
        var sparseMax = TimeSeriesAggregation.Max(sparse, Period.Hour);
        var sparseCount = TimeSeriesAggregation.Count(sparse, Period.Hour);
        var sparseResample = TimeSeriesAggregation.Resample(sparse, Period.FiveMinutes);

        sparseAggregate.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseAverage.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseMin.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseMax.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseCount.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseResample.Should().BeOfType<SortedArrayTimeSeries<int>>();
        sparseAggregate.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 6));
        sparseAverage.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 3));
        sparseMin.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 2));
        sparseMax.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 4));
        sparseCount.GetPoints().Should().Equal(new TimeSeriesPoint<int>(start, 2));
        sparseResample.GetPoints().Should().Equal(slots.GetPoints());

        IBoundedStepwiseTimeSeries<int> stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, start.AddMinutes(55), 3);
        stepwise.SetSegment(start.AddMinutes(30), start.AddHours(1), 5);

        var stepwiseAggregate = TimeSeriesAggregation.Sum(stepwise, Period.Hour);
        var stepwiseAverage = TimeSeriesAggregation.Average(stepwise, Period.Hour);
        var stepwiseMin = TimeSeriesAggregation.Min(stepwise, Period.Hour);
        var stepwiseMax = TimeSeriesAggregation.Max(stepwise, Period.Hour);
        var stepwiseCount = TimeSeriesAggregation.Count(stepwise, Period.Hour);
        var stepwiseResample = TimeSeriesAggregation.Resample(stepwise, Period.FiveMinutes);

        stepwiseAggregate.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseAverage.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseMin.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseMax.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseCount.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseResample.Should().BeOfType<StepwiseTimeSeries<int>>();
        stepwiseAggregate.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 48));
        stepwiseAverage.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 4));
        stepwiseMin.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 3));
        stepwiseMax.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 5));
        stepwiseCount.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(start, 12));
        stepwiseResample.GetChangePoints().Should().Equal(stepwise.GetChangePoints());
    }

    private static MethodInfo FindGenericOverload(string name, Type firstParameterTypeDefinition) =>
        typeof(TimeSeriesAggregation)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method =>
                method.Name == name &&
                method.IsGenericMethodDefinition &&
                method.GetParameters() is [{ ParameterType: var parameterType }, ..] &&
                parameterType.IsGenericType &&
                parameterType.GetGenericTypeDefinition() == firstParameterTypeDefinition);

    private static bool HasAggregateSpecializationSignature(MethodInfo method, string methodName, Type outTypeDefinition)
    {
        if (method.Name != methodName || !method.IsGenericMethodDefinition || method.ReturnType != typeof(bool))
            return false;

        var genericArguments = method.GetGenericArguments();
        if (genericArguments.Length != 3)
            return false;

        var inputType = genericArguments[0];
        var outputType = genericArguments[1];
        var aggregatorType = genericArguments[2];
        var parameters = method.GetParameters();
        if (parameters.Length != 4 ||
            parameters[0].ParameterType != typeof(IReadOnlyTimeSeries<>).MakeGenericType(inputType) ||
            parameters[1].ParameterType != typeof(Period) ||
            !parameters[2].IsOut ||
            parameters[3].ParameterType != aggregatorType)
        {
            return false;
        }

        return parameters[2].ParameterType.GetElementType() == outTypeDefinition.MakeGenericType(outputType);
    }

    private static bool HasResampleSpecializationSignature(MethodInfo method, string methodName, Type outTypeDefinition)
    {
        if (method.Name != methodName || !method.IsGenericMethodDefinition || method.ReturnType != typeof(bool))
            return false;

        var genericArguments = method.GetGenericArguments();
        if (genericArguments.Length != 1)
            return false;

        var genericType = genericArguments[0];
        var parameters = method.GetParameters();
        if (parameters.Length != 3 ||
            parameters[0].ParameterType != typeof(IReadOnlyTimeSeries<>).MakeGenericType(genericType) ||
            parameters[1].ParameterType != typeof(Period) ||
            !parameters[2].IsOut)
        {
            return false;
        }

        return parameters[2].ParameterType.GetElementType() == outTypeDefinition.MakeGenericType(genericType);
    }
}
