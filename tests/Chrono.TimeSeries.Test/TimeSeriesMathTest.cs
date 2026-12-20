using System.Linq;
using System.Reflection;
using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesMathTest
{
    [Fact]
    public void SortedArrayArithmeticReusesOutputWithoutStalePointsOrInputAliasing()
    {
        var t = DateTimeOffset.UnixEpoch;
        var left = new SortedArrayTimeSeries<double>(Period.Hour) { [t] = 3, [t.AddHours(1)] = 6 };
        var right = new SortedArrayTimeSeries<double>(Period.Hour) { [t] = 2 };
        var output = new SortedArrayTimeSeries<double>(Period.Hour, 0);

        TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero, output).Should().BeSameAs(output);
        output.Values.ToArray().Should().Equal(5, 6);
        TimeSeriesMath.Subtract(left, right, MissingValuePolicy.Intersection, output);
        output.Values.ToArray().Should().Equal(1);
        TimeSeriesMath.Multiply(left, 2d, output);
        output.Values.ToArray().Should().Equal(6, 12);
        right.Clear();
        TimeSeriesMath.Divide(left, right, MissingValuePolicy.Intersection, output);
        output.ExplicitPointCount.Should().Be(0);

        Assert.Throws<ArgumentException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Intersection, left));
        Assert.Throws<ArgumentException>(() => TimeSeriesMath.Multiply(left, 2d, left));
        left.Values.ToArray().Should().Equal(3, 6);
    }

    [Fact]
    public void SortedArrayAlignedMultiply_ShouldHandleVectorTailsAndDecimalFallback()
    {
        var start = DateTimeOffset.UnixEpoch;
        var doubles = new SortedArrayTimeSeries<double>(Period.Hour);
        var decimals = new SortedArrayTimeSeries<decimal>(Period.Hour);
        for (var i = 0; i < 33; i++)
        {
            doubles[start.AddHours(i)] = i + 0.5;
            decimals[start.AddHours(i)] = i + 0.5m;
        }

        TimeSeriesMath.Multiply(doubles, doubles).GetPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => (i + 0.5) * (i + 0.5)));
        TimeSeriesMath.Multiply(decimals, decimals).GetPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => (i + 0.5m) * (i + 0.5m)));
    }

    [Fact]
    public void SortedArrayAlignedAddition_ShouldIncludeTheTailAndOwnItsKeys()
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = new SortedArrayTimeSeries<double>(Period.Hour);
        var right = new SortedArrayTimeSeries<double>(Period.Hour);
        for (var i = 0; i < 33; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i)] = i + 0.5;
        }

        var sum = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);
        left.Remove(start);
        right.Remove(start.AddHours(1));

        sum.GetPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => 2 * i + 0.5));
        sum[start].Should().Be(0.5);
        sum[start.AddHours(1)].Should().Be(2.5);
    }

    [Fact]
    public void DenseIntersection_ShouldUseOnlyOverlappingSlotsAcrossBitsetWords()
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = new FixedSlotTimeSeries<int>(Period.Hour);
        var right = new FixedSlotTimeSeries<int>(Period.Hour);
        for (var i = 0; i < 67; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i + 2)] = i + 1;
        }

        var product = TimeSeriesMath.Multiply(left, right);
        product.MinDate.Should().Be(start.AddHours(2));
        product.MaxDate.Should().Be(start.AddHours(66));
        product.ExplicitPointCount.Should().Be(65);
        product.GetPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(2, 65).Select(i => i * (i - 1)));

        var difference = TimeSeriesMath.Subtract(right, left);
        difference.GetPoints().Select(point => point.Value).Should().Equal(Enumerable.Repeat(-1, 65));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void SortedArrayIntersection_ShouldExposeOnlyMatchesAndRemainIndependentlyWritable(int matches)
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = new SortedArrayTimeSeries<int>(Period.Hour);
        var right = new SortedArrayTimeSeries<int>(Period.Hour);
        for (var i = 0; i < 4; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i < matches ? i : i + 4)] = 10;
        }

        var sum = TimeSeriesMath.Add(left, right, MissingValuePolicy.Intersection);
        sum.ExplicitPointCount.Should().Be(matches);
        sum.GetPoints().Select(point => point.Value).Should().Equal(Enumerable.Range(10, matches));

        sum[start.AddHours(matches)] = 42;
        var scaled = TimeSeriesMath.Multiply(sum, 2);
        scaled[start.AddHours(-1)] = -1;
        scaled[start.AddHours(matches)] = 0;

        sum.MinDate.Should().Be(start);
        sum[start.AddHours(matches)].Should().Be(42);
        left[start].Should().Be(0);
        right.ExplicitPointCount.Should().Be(4);
    }

    [Fact]
    public void ArithmeticSpecializationApis_ShouldExposeMajorTargetFamilies()
    {
        var methods = typeof(TimeSeriesMath)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.Name.StartsWith("Try", StringComparison.Ordinal))
            .ToList();

        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryAddAsFixedSlotTimeSeries", typeof(FixedSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryAddAsDynamicSlotTimeSeries", typeof(DynamicSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryAddAsBoundedStepwiseTimeSeries", typeof(StepwiseTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TrySubtractAsFixedSlotTimeSeries", typeof(FixedSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TrySubtractAsDynamicSlotTimeSeries", typeof(DynamicSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TrySubtractAsBoundedStepwiseTimeSeries", typeof(StepwiseTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryMultiplyAsFixedSlotTimeSeries", typeof(FixedSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryMultiplyAsDynamicSlotTimeSeries", typeof(DynamicSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryMultiplyAsBoundedStepwiseTimeSeries", typeof(StepwiseTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryDivideAsFixedSlotTimeSeries", typeof(FixedSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryDivideAsDynamicSlotTimeSeries", typeof(DynamicSlotTimeSeries<>)));
        methods.Should().Contain(method => HasBinarySpecializationSignature(method, "TryDivideAsBoundedStepwiseTimeSeries", typeof(StepwiseTimeSeries<>)));
    }

    [Theory]
    [InlineData(nameof(TimeSeriesMath.Add))]
    [InlineData(nameof(TimeSeriesMath.Subtract))]
    [InlineData(nameof(TimeSeriesMath.Multiply))]
    [InlineData(nameof(TimeSeriesMath.Divide))]
    public void SparseBinaryOverloads_ShouldExposeExpectedResultMatrix(string methodName)
    {
        GetSparseBinaryOverload(methodName, typeof(IReadOnlySparseTimeSeries<int>), typeof(IReadOnlySparseTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));

        GetSparseBinaryOverload(methodName, typeof(SortedArrayTimeSeries<int>), typeof(SortedArrayTimeSeries<int>))
            .ReturnType.Should().Be(typeof(SortedArrayTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(FixedSlotTimeSeries<int>), typeof(FixedSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(FixedSlotTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(DynamicSlotTimeSeries<int>), typeof(DynamicSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(DynamicSlotTimeSeries<int>));

        GetSparseBinaryOverload(methodName, typeof(SortedArrayTimeSeries<int>), typeof(FixedSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(SortedArrayTimeSeries<int>), typeof(DynamicSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(FixedSlotTimeSeries<int>), typeof(DynamicSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(FixedSlotTimeSeries<int>), typeof(SortedArrayTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(DynamicSlotTimeSeries<int>), typeof(SortedArrayTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(DynamicSlotTimeSeries<int>), typeof(FixedSlotTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(IReadOnlySparseTimeSeries<int>), typeof(IBoundedStepwiseTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
        GetSparseBinaryOverload(methodName, typeof(IBoundedStepwiseTimeSeries<int>), typeof(IReadOnlySparseTimeSeries<int>))
            .ReturnType.Should().Be(typeof(IReadOnlySparseTimeSeries<int>));
    }

    [Fact]
    public void SortedArray_Add_Subtract_Multiply_Divide_ShouldWorkWithIntersection()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);
        var t2 = t1.AddMinutes(5);

        var a = new SortedArrayTimeSeries<double>(Period.FiveMinutes);
        var b = new SortedArrayTimeSeries<double>(Period.FiveMinutes);

        a[t0] = 10;
        a[t1] = 20;
        b[t1] = 4;
        b[t2] = 8;

        var add = TimeSeriesMath.Add(a, b, MissingValuePolicy.Intersection);
        var sub = TimeSeriesMath.Subtract(a, b, MissingValuePolicy.Intersection);
        var mul = TimeSeriesMath.Multiply(a, b, MissingValuePolicy.Intersection);
        var div = TimeSeriesMath.Divide(a, b, MissingValuePolicy.Intersection);

        add.ExplicitPointCount.Should().Be(1);
        add[t1].Should().Be(24);
        sub[t1].Should().Be(16);
        mul[t1].Should().Be(80);
        div[t1].Should().Be(5);
    }

    [Fact]
    public void SortedArray_UnionWithZero_ShouldIncludeAllKeys()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);

        var a = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        var b = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

        a[t0] = 2;
        b[t1] = 3;

        var add = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);

        add.ExplicitPointCount.Should().Be(2);
        add[t0].Should().Be(2);
        add[t1].Should().Be(3);
    }

    [Fact]
    public void ScalarOperations_ShouldWork()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);

        var source = new SortedArrayTimeSeries<decimal>(Period.FiveMinutes);
        source[t0] = 2m;
        source[t1] = 8m;

        var multiplied = TimeSeriesMath.Multiply(source, 2m);
        var added = TimeSeriesMath.Add(source, 3m);
        var divided = TimeSeriesMath.Divide(source, 2m);

        multiplied[t0].Should().Be(4m);
        multiplied[t1].Should().Be(16m);
        added[t0].Should().Be(5m);
        divided[t1].Should().Be(4m);
    }

    [Fact]
    public void RegularSeries_BinaryAndScalarOperations_ShouldWork()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);

        var a = new FixedSlotTimeSeries<double>(Period.FiveMinutes);
        var b = new FixedSlotTimeSeries<double>(Period.FiveMinutes);

        a[start] = 1;
        a[start.AddMinutes(5)] = 2;
        b[start] = 10;
        b[start.AddMinutes(5)] = 20;

        var add = TimeSeriesMath.Add(a, b);
        var scaled = TimeSeriesMath.Multiply(a, 3d);

        add[start].Should().Be(11);
        add[start.AddMinutes(5)].Should().Be(22);
        scaled[start].Should().Be(3);
        scaled[start.AddMinutes(5)].Should().Be(6);
    }

    [Fact]
    public void SparseFamilyMath_ShouldWorkAcrossImplementationsThroughSparseContract()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);

        IReadOnlySparseTimeSeries<int> left = new FixedSlotTimeSeries<int>(Period.FiveMinutes);
        var rightSeries = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IReadOnlySparseTimeSeries<int> right = rightSeries;

        ((ITimeSeries<int>)left)[start] = 2;
        ((ITimeSeries<int>)left)[middle] = 4;
        rightSeries[middle] = 10;
        rightSeries[end] = 20;

        var union = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);

        union.ExplicitPointCount.Should().Be(3);
        union[start].Should().Be(2);
        union[middle].Should().Be(14);
        union[end].Should().Be(20);
        union.GetPoints().Select(point => point.Timestamp).Should().Equal(start, middle, end);
    }

    [Fact]
    public void SparseFamilyMath_MixedConcreteInputs_ShouldRouteThroughCompatibilityResult()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        var left = new FixedSlotTimeSeries<int>(Period.FiveMinutes);
        var right = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);

        left[start] = 2;
        left[middle] = 4;
        right[middle] = 10;
        right[end] = 20;

        IReadOnlySparseTimeSeries<int> union = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);

        union.Should().BeOfType<SortedArrayTimeSeries<int>>();
        union.ExplicitPointCount.Should().Be(3);
        union.MinDate.Should().Be(start);
        union.MaxDate.Should().Be(end);
        union[start].Should().Be(2);
        union[middle].Should().Be(14);
        union[end].Should().Be(20);
    }

    [Fact]
    public void SparseFamilyMath_MixedConcreteInputs_ShouldKeepMissingValuePolicyExplicit()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        var left = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        var right = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);

        left[start] = 7;
        left[middle] = 11;
        right[middle] = 3;
        right[end] = 5;

        var intersection = TimeSeriesMath.Subtract(left, right, MissingValuePolicy.Intersection);
        Action throwOnMissing = () => TimeSeriesMath.Subtract(left, right, MissingValuePolicy.Throw);

        intersection.Should().BeOfType<SortedArrayTimeSeries<int>>();
        intersection.ExplicitPointCount.Should().Be(1);
        intersection.MinDate.Should().Be(middle);
        intersection.MaxDate.Should().Be(middle);
        intersection[middle].Should().Be(8);
        throwOnMissing.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TryAddAsDynamicSlotTimeSeries_ShouldSucceedForSemanticallySparseArithmetic()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        IReadOnlyTimeSeries<int> left = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IReadOnlyTimeSeries<int> right = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)left)[start] = 2;
        ((ITimeSeries<int>)left)[middle] = 4;
        ((ITimeSeries<int>)right)[middle] = 10;
        ((ITimeSeries<int>)right)[end] = 20;

        var success = TimeSeriesMath.TryAddAsDynamicSlotTimeSeries(left, right, out var result, MissingValuePolicy.UnionWithZero);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<DynamicSlotTimeSeries<int>>();
        result!.ExplicitPointCount.Should().Be(3);
        result[start].Should().Be(2);
        result[middle].Should().Be(14);
        result[end].Should().Be(20);
    }

    [Fact]
    public void TryAddAsFixedSlotTimeSeries_ShouldSucceedForFixedPeriodSparseArithmetic()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        IReadOnlyTimeSeries<int> left = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IReadOnlyTimeSeries<int> right = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)left)[start] = 2;
        ((ITimeSeries<int>)left)[middle] = 4;
        ((ITimeSeries<int>)right)[middle] = 10;
        ((ITimeSeries<int>)right)[end] = 20;

        var success = TimeSeriesMath.TryAddAsFixedSlotTimeSeries(left, right, out var result, MissingValuePolicy.UnionWithZero);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<FixedSlotTimeSeries<int>>();
        result!.ExplicitPointCount.Should().Be(3);
        result[start].Should().Be(2);
        result[middle].Should().Be(14);
        result[end].Should().Be(20);
    }

    [Fact]
    public void TryAddAsFixedSlotTimeSeries_ShouldFailWhenThePeriodCannotUseFixedSlots()
    {
        var january = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var february = january.AddMonths(1);
        IReadOnlyTimeSeries<int> left = new SortedArrayTimeSeries<int>(Period.Month);
        IReadOnlyTimeSeries<int> right = new DynamicSlotTimeSeries<int>(Period.Month);

        ((ITimeSeries<int>)left)[january] = 2;
        ((ITimeSeries<int>)right)[february] = 3;

        var success = TimeSeriesMath.TryAddAsFixedSlotTimeSeries(left, right, out var result, MissingValuePolicy.UnionWithZero);

        success.Should().BeFalse();
        result.Should().BeNull();
    }

    [Theory]
    [InlineData("TryAddAsFixedSlotTimeSeries")]
    [InlineData("TryAddAsDynamicSlotTimeSeries")]
    [InlineData("TrySubtractAsFixedSlotTimeSeries")]
    [InlineData("TrySubtractAsDynamicSlotTimeSeries")]
    [InlineData("TryMultiplyAsFixedSlotTimeSeries")]
    [InlineData("TryMultiplyAsDynamicSlotTimeSeries")]
    [InlineData("TryDivideAsFixedSlotTimeSeries")]
    [InlineData("TryDivideAsDynamicSlotTimeSeries")]
    public void SparseTargetSpecialization_ShouldRejectBoundedStepwiseArithmeticSemanticsConsistently(string methodName)
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var end = start.AddMinutes(10);
        IReadOnlyTimeSeries<int> left = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, end, 12);
        IReadOnlyTimeSeries<int> right = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, end, 3);

        var invocation = InvokeBinarySpecialization(methodName, left, right, MissingValuePolicy.UnionWithZero);

        invocation.Success.Should().BeFalse();
        invocation.Result.Should().BeNull();
    }

    [Theory]
    [InlineData("TryAddAsBoundedStepwiseTimeSeries")]
    [InlineData("TrySubtractAsBoundedStepwiseTimeSeries")]
    [InlineData("TryMultiplyAsBoundedStepwiseTimeSeries")]
    [InlineData("TryDivideAsBoundedStepwiseTimeSeries")]
    public void BoundedStepwiseSpecialization_ShouldRejectSparseArithmeticSemanticsConsistently(string methodName)
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var next = start.AddMinutes(5);
        IReadOnlyTimeSeries<int> left = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IReadOnlyTimeSeries<int> right = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);

        ((ITimeSeries<int>)left)[start] = 12;
        ((ITimeSeries<int>)right)[next] = 3;

        var invocation = InvokeBinarySpecialization(methodName, left, right, MissingValuePolicy.UnionWithZero);

        invocation.Success.Should().BeFalse();
        invocation.Result.Should().BeNull();
    }

    [Fact]
    public void TryMultiplyAsBoundedStepwiseTimeSeries_ShouldSucceedForBoundedStepwiseArithmetic()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        IReadOnlyTimeSeries<int> left = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, end, 2);
        IReadOnlyTimeSeries<int> right = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, end, 10);

        ((ITimeSeries<int>)right)[middle] = 5;

        var success = TimeSeriesMath.TryMultiplyAsBoundedStepwiseTimeSeries(left, right, out var result);

        success.Should().BeTrue();
        result.Should().NotBeNull();
        result.Should().BeOfType<StepwiseTimeSeries<int>>();
        result!.LogicalRangeStart.Should().Be(start);
        result.LogicalRangeEnd.Should().Be(end);
        result[start].Should().Be(20);
        result[middle].Should().Be(10);
        result[end].Should().Be(20);
    }

    [Fact]
    public void SparseAndBoundedStepwiseMath_Intersection_ShouldPreserveSparsePoints()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        var after = start.AddMinutes(15);
        var sparse = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IBoundedStepwiseTimeSeries<int> stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, middle, after, 10);

        sparse[start] = 2;
        sparse[middle] = 3;
        sparse[end] = 5;

        var result = TimeSeriesMath.Add(sparse, stepwise, MissingValuePolicy.Intersection);

        result.Should().BeAssignableTo<IReadOnlySparseTimeSeries<int>>();
        result.ExplicitPointCount.Should().Be(2);
        result.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(middle, 13),
            new TimeSeriesPoint<int>(end, 15));
    }

    [Fact]
    public void SparseAndBoundedStepwiseMath_UnionWithZero_ShouldNotDensifySparseResults()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(5);
        var end = start.AddMinutes(10);
        IBoundedStepwiseTimeSeries<int> stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, end, 10);
        var sparse = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

        sparse[start] = 2;
        sparse[end] = 3;

        var result = TimeSeriesMath.Subtract(stepwise, sparse, MissingValuePolicy.UnionWithZero);

        result.Should().BeAssignableTo<IReadOnlySparseTimeSeries<int>>();
        result.ExplicitPointCount.Should().Be(2);
        result.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 8),
            new TimeSeriesPoint<int>(end, 7));
        result.TryGetValue(middle, out _).Should().BeFalse();
    }

    [Fact]
    public void SparseAndBoundedStepwiseMath_ShouldRequireExplicitPeriodCompatibility()
    {
        var timestamp = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sparse = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        IBoundedStepwiseTimeSeries<int> stepwise = new StepwiseTimeSeries<int>(Period.Hour, timestamp, timestamp.AddHours(1), 10);

        sparse[timestamp] = 2;

        Action act = () => TimeSeriesMath.Multiply(sparse, stepwise, MissingValuePolicy.UnionWithZero);

        act.Should().Throw<InvalidOperationException>().WithMessage("Periods must match.");
    }

    [Fact]
    public void SparseFamilyMath_ExactConcreteInputs_ShouldPreserveConcreteResultFamily()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var next = start.AddMinutes(5);

        var sortedLeft = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        var sortedRight = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        sortedLeft[start] = 2;
        sortedRight[start] = 3;

        var fixedLeft = new FixedSlotTimeSeries<int>(Period.FiveMinutes);
        var fixedRight = new FixedSlotTimeSeries<int>(Period.FiveMinutes);
        fixedLeft[start] = 5;
        fixedRight[start] = 7;

        var dynamicLeft = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);
        var dynamicRight = new DynamicSlotTimeSeries<int>(Period.FiveMinutes);
        dynamicLeft[next] = 11;
        dynamicRight[next] = 13;

        TimeSeriesMath.Add(sortedLeft, sortedRight).Should().BeOfType<SortedArrayTimeSeries<int>>();
        TimeSeriesMath.Add(fixedLeft, fixedRight).Should().BeOfType<FixedSlotTimeSeries<int>>();
        TimeSeriesMath.Add(dynamicLeft, dynamicRight).Should().BeOfType<DynamicSlotTimeSeries<int>>();
    }

    [Fact]
    public void SlotBackedMath_ShouldPreserveSparsePresenceWhenResultWindowsHaveExcessCapacity()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var gap = start.AddMinutes(5);
        var end = start.AddMinutes(10);

        var fixedSlot = new FixedSlotTimeSeries<int>(Period.FiveMinutes, 256);
        fixedSlot[start] = 2;
        fixedSlot[end] = 6;

        var dynamicSlot = new DynamicSlotTimeSeries<int>(Period.FiveMinutes, AlignMode.Strict, 256);
        dynamicSlot[start] = 3;
        dynamicSlot[end] = 9;

        var fixedResult = TimeSeriesMath.Multiply(fixedSlot, 2);
        var dynamicResult = TimeSeriesMath.Add(dynamicSlot, 4);

        fixedResult.Should().BeOfType<FixedSlotTimeSeries<int>>();
        fixedResult.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 4),
            new TimeSeriesPoint<int>(end, 12));
        fixedResult.TryGetValue(gap, out _).Should().BeFalse();

        dynamicResult.Should().BeOfType<DynamicSlotTimeSeries<int>>();
        dynamicResult.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 7),
            new TimeSeriesPoint<int>(end, 13));
        dynamicResult.TryGetValue(gap, out _).Should().BeFalse();
    }

    [Fact]
    public void FixedSlotDenseAdd_ShouldConstructACompleteResultAcrossPresenceWords()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var left = new FixedSlotTimeSeries<int>(Period.FiveMinutes, 130);
        var right = new FixedSlotTimeSeries<int>(Period.FiveMinutes, 130);

        for (var i = 0; i < 130; i++)
        {
            var timestamp = start.AddMinutes(i * 5);
            left[timestamp] = i;
            right[timestamp] = i * 2;
        }

        var result = TimeSeriesMath.Add(left, right);

        result.Should().BeOfType<FixedSlotTimeSeries<int>>();
        result.ExplicitPointCount.Should().Be(130);
        result.GetPoints().Should().HaveCount(130);
        result[start.AddMinutes(129 * 5)].Should().Be(129 * 3);
    }

    [Fact]
    public void SlotBackedFamilies_ShouldNotExposeLegacyRawStorageHooks()
    {
        var legacyMembers = new[]
        {
            "Window",
            "ValueSpan",
            "MutableValueSpan",
            "PresenceBits",
            "InitializeWindow",
            "MarkPresentAt"
        };

        foreach (var type in new[] { typeof(FixedSlotTimeSeries<int>), typeof(DynamicSlotTimeSeries<int>) })
        {
            var memberNames = type
                .GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(member => member.Name);

            memberNames.Should().NotContain(legacyMembers);
        }
    }

    private static MethodInfo GetSparseBinaryOverload(string methodName, Type leftType, Type rightType)
    {
        return typeof(TimeSeriesMath)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(method => method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(int)) : method)
            .Single(method =>
            {
                if (method.Name != methodName)
                    return false;

                var parameters = method.GetParameters();
                return parameters.Length == 3
                    && parameters[0].ParameterType == leftType
                    && parameters[1].ParameterType == rightType
                    && parameters[2].ParameterType == typeof(MissingValuePolicy);
            });
    }

    private static bool HasBinarySpecializationSignature(MethodInfo method, string methodName, Type outTypeDefinition)
    {
        if (method.Name != methodName || !method.IsGenericMethodDefinition || method.ReturnType != typeof(bool))
            return false;

        var genericType = method.GetGenericArguments()[0];
        var parameters = method.GetParameters();
        if (parameters.Length != 4 ||
            parameters[0].ParameterType != typeof(IReadOnlyTimeSeries<>).MakeGenericType(genericType) ||
            parameters[1].ParameterType != typeof(IReadOnlyTimeSeries<>).MakeGenericType(genericType) ||
            !parameters[2].IsOut ||
            parameters[3].ParameterType != typeof(MissingValuePolicy))
        {
            return false;
        }

        return parameters[2].ParameterType.GetElementType() == outTypeDefinition.MakeGenericType(genericType);
    }

    private static (bool Success, object? Result) InvokeBinarySpecialization(
        string methodName,
        IReadOnlyTimeSeries<int> left,
        IReadOnlyTimeSeries<int> right,
        MissingValuePolicy policy)
    {
        var method = typeof(TimeSeriesMath)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(candidate => candidate.Name == methodName && candidate.IsGenericMethodDefinition)
            .MakeGenericMethod(typeof(int));

        var arguments = new object?[] { left, right, null, policy };
        var success = (bool)method.Invoke(null, arguments)!;
        return (success, arguments[2]);
    }


    [Fact]
    public void BoundedStepwiseMath_ShouldUseDenseLogicalRangeSemantics()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var second = start.AddMinutes(5);
        var third = start.AddMinutes(10);
        var end = start.AddMinutes(15);

        IBoundedStepwiseTimeSeries<int> left = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, third, 1);
        IBoundedStepwiseTimeSeries<int> right = new StepwiseTimeSeries<int>(Period.FiveMinutes, second, end, 10);

        left[second] = 2;
        left[third] = 2;

        var sum = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);

        sum.LogicalRangeStart.Should().Be(start);
        sum.LogicalRangeEnd.Should().Be(end);
        sum[start].Should().Be(1);
        sum[second].Should().Be(12);
        sum[third].Should().Be(12);
        sum[end].Should().Be(10);
        sum.GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 1),
            new TimeSeriesPoint<int>(second, 12),
            new TimeSeriesPoint<int>(end, 10));
    }

    [Fact]
    public void BoundedStepwiseUnionWithZero_ShouldRejectDisconnectedLogicalRanges()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var leftEnd = start.AddMinutes(10);
        var rightStart = start.AddMinutes(20);
        var rightEnd = start.AddMinutes(30);
        IBoundedStepwiseTimeSeries<int> left = new StepwiseTimeSeries<int>(Period.FiveMinutes, start, leftEnd, 1);
        IBoundedStepwiseTimeSeries<int> right = new StepwiseTimeSeries<int>(Period.FiveMinutes, rightStart, rightEnd, 2);

        Action act = () => TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);

        act.Should().Throw<InvalidOperationException>();
    }
}
