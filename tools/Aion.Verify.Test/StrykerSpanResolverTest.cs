using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class StrykerSpanResolverTest
{
    private const string SampleNumericSpanOperationsLf =
        "using System.Numerics;\n" +
        "namespace Aion;\n" +
        "internal readonly struct AddOperator<T> : INumericOperator<T> where T : struct, INumber<T>\n" +
        "{\n" +
        "    public T Apply(T left, T right) => left + right;\n" +
        "    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;\n" +
        "    public bool CanVectorize => true;\n" +
        "}\n" +
        "internal readonly struct SubtractOperator<T> : INumericOperator<T> where T : struct, INumber<T>\n" +
        "{\n" +
        "    public T Apply(T left, T right) => left - right;\n" +
        "    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left - right;\n" +
        "    public bool CanVectorize => true;\n" +
        "}\n" +
        "internal readonly struct MultiplyOperator<T> : INumericOperator<T> where T : struct, INumber<T>\n" +
        "{\n" +
        "    public T Apply(T left, T right) => left * right;\n" +
        "    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left * right;\n" +
        "    public bool CanVectorize => true;\n" +
        "}\n" +
        "internal readonly struct DivideOperator<T> : INumericOperator<T> where T : struct, INumber<T>\n" +
        "{\n" +
        "    public T Apply(T left, T right) => left / right;\n" +
        "    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left / right;\n" +
        "    public bool CanVectorize => typeof(T) == typeof(double) || typeof(T) == typeof(float);\n" +
        "}\n";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Resolve_ShouldComputeExactZeroBasedExclusiveEndOffsetsForBothLfAndCrlf(string lineEnding)
    {
        var content = SampleNumericSpanOperationsLf.Replace("\n", lineEnding, StringComparison.Ordinal);
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(content);

        var scope = StrykerSpanResolver.Resolve(
            temp.Root,
            ["src/Aion/Internal/Operations/NumericSpanOperations.cs"]);

        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().HaveCount(4);

        var addSite = scope.Sites.Single(s => s.OperatorName == "AddOperator<T>");
        var sliced = content[addSite.StartOffset..addSite.EndOffset];

        // Exact slice covers both scalar and vector Apply lines, excluding CanVectorize to avoid equivalent boolean mutants.
        sliced.Should().Contain("public T Apply(T left, T right) => left + right;");
        sliced.Should().Contain("public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;");
        sliced.Should().NotContain("CanVectorize");

        // Verify independent expected offsets for LF vs CRLF differ due to 2-char CRLF line endings.
        var expectedScalarStart = content.IndexOf("public T Apply(T left, T right) => left + right;", StringComparison.Ordinal);
        var vectorLine = "public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;";
        var expectedVectorEnd = content.IndexOf(vectorLine, StringComparison.Ordinal) + vectorLine.Length;

        addSite.StartOffset.Should().Be(expectedScalarStart);
        addSite.EndOffset.Should().Be(expectedVectorEnd);
        addSite.ScalarLine.Should().Be(5);
        addSite.VectorLine.Should().Be(6);
        addSite.MutateArgument.Should().Be($"Internal/Operations/NumericSpanOperations.cs{{{expectedScalarStart}..{expectedVectorEnd}}}");
    }

    [Theory]
    [InlineData("src/Aion/TimeSeriesMath.cs")]
    [InlineData("src/Aion/TimeSeries.cs")]
    [InlineData("src/Aion.NodaTime/NodaTimeSeriesMath.cs")]
    [InlineData("src/Aion.NodaTime/NodaTimeSeries.cs")]
    public void Resolve_ShouldMapDelegatingWrappersToCurrentGenericArithmeticOperatorSpans(string wrapperPath)
    {
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(SampleNumericSpanOperationsLf);

        var scope = StrykerSpanResolver.Resolve(temp.Root, [wrapperPath]);

        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Select(s => s.OperatorName).Should().Equal(
            "AddOperator<T>",
            "SubtractOperator<T>",
            "MultiplyOperator<T>",
            "DivideOperator<T>");
        scope.ResolvedWrappers.Should().Contain(w => w.Contains(wrapperPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resolve_ShouldReturnEmptyScopeForNonArithmeticFiles()
    {
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(SampleNumericSpanOperationsLf);

        var scope = StrykerSpanResolver.Resolve(
            temp.Root,
            ["src/Aion/PeriodGeometry.cs", "docs/users/getting-started.md"]);

        scope.IsEmpty.Should().BeTrue();
        scope.Sites.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_WithIncludeAllOperators_ShouldPopulateNonEmptyScopeEvenWithoutChangedFiles()
    {
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(SampleNumericSpanOperationsLf);

        var scope = StrykerSpanResolver.Resolve(temp.Root, [], includeAllOperators: true);

        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().HaveCount(4);
    }

    [Fact]
    public void Resolve_WithExplicitOperatorSelector_ShouldNarrowToMatchingOperator()
    {
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(SampleNumericSpanOperationsLf);

        var scope = StrykerSpanResolver.Resolve(
            temp.Root,
            ["src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator"]);

        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().ContainSingle();
        scope.Sites[0].OperatorName.Should().Be("AddOperator<T>");
    }

    [Fact]
    public void Resolve_WithNumericSpanOperationsLineRange_ShouldSelectOnlyOverlappingOperatorsWithoutErrors()
    {
        using var temp = TempSpanRepo.CreateWithNumericSpanOperations(SampleNumericSpanOperationsLf);

        var scope = StrykerSpanResolver.Resolve(
            temp.Root,
            ["src/Aion/Internal/Operations/NumericSpanOperations.cs:5-6"]);

        scope.ResolutionErrors.Should().BeEmpty();
        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().ContainSingle();
        scope.Sites[0].OperatorName.Should().Be("AddOperator<T>");
    }

    [Fact]
    public void Resolve_WithNonArithmeticSlotWindowLineRange_ShouldReturnEmptyScopeWithoutErrors()
    {
        var repoRoot = FindRepoRoot();

        var scope = StrykerSpanResolver.Resolve(
            repoRoot,
            ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"]);

        scope.ResolutionErrors.Should().BeEmpty();
        scope.IsEmpty.Should().BeTrue();
        scope.Sites.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_WithArithmeticSlotWindowLineRange_ShouldResolveCanonicalOperatorsWithoutErrors()
    {
        var repoRoot = FindRepoRoot();

        var scope = StrykerSpanResolver.Resolve(
            repoRoot,
            ["src/Aion/Internal/Storage/SlotWindow.cs:240-340"]);

        scope.ResolutionErrors.Should().BeEmpty();
        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().HaveCount(4);
    }

    [Fact]
    public void Resolve_AgainstActualRepositorySource_ShouldProduceValidSpansWithoutHardcodedOffsets()
    {
        var repoRoot = FindRepoRoot();
        var scope = StrykerSpanResolver.Resolve(repoRoot, ["src/Aion/TimeSeriesMath.cs"]);

        scope.IsEmpty.Should().BeFalse();
        scope.Sites.Should().HaveCount(4);

        var source = File.ReadAllText(Path.Combine(repoRoot, "src", "Aion", "Internal", "Operations", "NumericSpanOperations.cs"));
        foreach (var site in scope.Sites)
        {
            site.StartOffset.Should().BeGreaterThanOrEqualTo(0);
            site.EndOffset.Should().BeGreaterThan(site.StartOffset);
            site.EndOffset.Should().BeLessThanOrEqualTo(source.Length);
            var text = source[site.StartOffset..site.EndOffset];
            text.Should().Contain("Apply(T left, T right)");
            text.Should().Contain("Apply(Vector<T> left, Vector<T> right)");
        }
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Aion.slnx")))
                return current.FullName;
            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate Aion.slnx.");
    }

    private sealed class TempSpanRepo : IDisposable
    {
        public string Root { get; }

        private TempSpanRepo(string root) => Root = root;

        public static TempSpanRepo CreateWithNumericSpanOperations(string content)
        {
            var root = Path.Combine(
                AppContext.BaseDirectory,
                "stryker-span-tests",
                Guid.NewGuid().ToString("N"));
            var opsDir = Path.Combine(root, "src", "Aion", "Internal", "Operations");
            Directory.CreateDirectory(opsDir);
            File.WriteAllText(Path.Combine(opsDir, "NumericSpanOperations.cs"), content);
            return new TempSpanRepo(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
