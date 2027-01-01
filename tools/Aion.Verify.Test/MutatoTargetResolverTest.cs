using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class MutatoTargetResolverTest
{
    [Fact]
    public void Resolve_WhenNoCoreFilesInScope_ShouldReturnEmptyFilters()
    {
        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: ["docs/users/getting-started.md", "src/Aion.Formulas/FormulaEngine.cs", "tests/Aion.Test/TimeSeriesTest.cs"]);

        selection.MutatoFileFilters.Should().BeEmpty();
        selection.FollowedFromWrappers.Should().BeEmpty();
        selection.MissingOperators.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_ForDirectCoreFileAndLineRange_ShouldPreserveExactLineRangeTarget()
    {
        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"]);

        selection.MutatoFileFilters.Should().Equal("src/Aion/Internal/Storage/SlotWindow.cs:115-129");
        selection.FollowedFromWrappers.Should().BeEmpty();
        selection.MissingOperators.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_ForDelegatingWrapperTimeSeriesMath_ShouldFollowToImplementationFilesAndReportMissingOperators()
    {
        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: ["src/Aion/TimeSeriesMath.cs"]);

        selection.MutatoFileFilters.Should().NotContain("src/Aion/TimeSeriesMath.cs");
        selection.MutatoFileFilters.Should().Contain("src/Aion/Internal/Operations/NumericSpanOperations.cs");
        selection.MutatoFileFilters.Should().Contain("src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs");
        selection.MutatoFileFilters.Should().Contain("src/Aion/Internal/Operations/SortedArrayMath.cs");
        selection.MutatoFileFilters.Should().Contain(f => f.StartsWith("src/Aion/Internal/Storage/SlotWindow.cs", StringComparison.OrdinalIgnoreCase));

        selection.FollowedFromWrappers.Should().ContainSingle()
            .Which.Should().Contain("src/Aion/TimeSeriesMath.cs");
        selection.MissingOperators.Should().ContainSingle()
            .Which.Should().Contain("NumericSpanOperations.cs")
            .And.Contain("AddOperator");
    }

    [Fact]
    public void Resolve_ForChangedLinesMap_ShouldNarrowUnrangedCoreFileToChangedLineWindows()
    {
        var changedLines = new Dictionary<string, IReadOnlyList<LineRange>>(StringComparer.OrdinalIgnoreCase)
        {
            ["src/Aion/Internal/Storage/SlotWindow.cs"] = [new LineRange(118, 118)]
        };

        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            changedLinesByFile: changedLines);

        selection.MutatoFileFilters.Should().ContainSingle()
            .Which.Should().Match("src/Aion/Internal/Storage/SlotWindow.cs:*");
    }

    [Theory]
    [InlineData("src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator", "src/Aion/Internal/Operations/NumericSpanOperations.cs:14-19")]
    [InlineData("src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator<T>", "src/Aion/Internal/Operations/NumericSpanOperations.cs:14-19")]
    [InlineData("src/Aion/Internal/Operations/NumericSpanOperations.cs:SubtractOperator", "src/Aion/Internal/Operations/NumericSpanOperations.cs:21-26")]
    [InlineData("src/Aion/Internal/Operations/NumericSpanOperations.cs:MultiplyOperator", "src/Aion/Internal/Operations/NumericSpanOperations.cs:28-33")]
    [InlineData("src/Aion/Internal/Operations/NumericSpanOperations.cs:DivideOperator", "src/Aion/Internal/Operations/NumericSpanOperations.cs:35-40")]
    public void Resolve_ForSymbolicOperatorTarget_ShouldResolveTypeLineRangeAndReportMissingOperators(
        string candidate,
        string expectedFilter)
    {
        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: [candidate]);

        selection.MutatoFileFilters.Should().Equal(expectedFilter);
        selection.MissingOperators.Should().ContainSingle()
            .Which.Should().Contain("NumericSpanOperations.cs")
            .And.Contain("AddOperator");
    }

    [Fact]
    public void Resolve_ForUnmatchedSymbolicSuffix_ShouldFallBackToCoreFilePathInsteadOfDroppingTarget()
    {
        var selection = MutatoTargetResolver.Resolve(
            repoRoot: FindRepoRoot(),
            candidatePaths: ["src/Aion/Internal/Operations/NumericSpanOperations.cs:NonExistentOperator"]);

        selection.MutatoFileFilters.Should().Equal("src/Aion/Internal/Operations/NumericSpanOperations.cs");
        selection.MissingOperators.Should().ContainSingle();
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
}
