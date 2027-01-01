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
