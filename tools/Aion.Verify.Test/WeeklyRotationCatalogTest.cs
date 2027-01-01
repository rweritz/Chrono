using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class WeeklyRotationCatalogTest
{
    [Fact]
    public void Slots_ShouldContainFourDocumentedCoreSlicesWhoseFilesExistInRepository()
    {
        var repoRoot = FindRepoRoot();

        WeeklyRotationCatalog.Slots.Select(s => s.Name).Should().Equal(
            "storage-window",
            "storage-arithmetic",
            "aggregation-geometry",
            "series-generation");

        for (var i = 0; i < WeeklyRotationCatalog.Slots.Count; i++)
        {
            var slot = WeeklyRotationCatalog.Slots[i];
            slot.Index.Should().Be(i);
            slot.Description.Should().NotBeNullOrWhiteSpace();
            slot.MutatoTargets.Should().NotBeEmpty();

            foreach (var target in slot.MutatoTargets.Concat(slot.StrykerTargets))
            {
                var fullPath = Path.Combine(repoRoot, target.Replace('/', Path.DirectorySeparatorChar));
                File.Exists(fullPath).Should().BeTrue($"rotation target '{target}' in slot '{slot.Name}' must exist in src/Aion/");
            }
        }

        var arithmeticSlot = WeeklyRotationCatalog.Slots.Single(s => s.Name == "storage-arithmetic");
        arithmeticSlot.StrykerTargets.Should().Contain("src/Aion/Internal/Operations/NumericSpanOperations.cs");
    }

    [Theory]
    [InlineData(2026, 1, 4, 2026, 1, "storage-window")]       // ISO week 1 -> index 0
    [InlineData(2026, 1, 11, 2026, 2, "storage-arithmetic")]  // ISO week 2 -> index 1
    [InlineData(2026, 1, 18, 2026, 3, "aggregation-geometry")] // ISO week 3 -> index 2
    [InlineData(2026, 1, 25, 2026, 4, "series-generation")]   // ISO week 4 -> index 3
    [InlineData(2026, 2, 1, 2026, 5, "storage-window")]       // ISO week 5 -> wraps to index 0
    public void TryResolve_WithoutExplicitSlot_ShouldRotateDeterministicallyByIsoWeek(
        int year,
        int month,
        int day,
        int expectedIsoYear,
        int expectedIsoWeek,
        string expectedSlotName)
    {
        var date = new DateTimeOffset(year, month, day, 4, 0, 0, TimeSpan.Zero);

        var ok = WeeklyRotationCatalog.TryResolve(null, date, out var selection, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
        selection.Should().NotBeNull();
        selection!.IsoYear.Should().Be(expectedIsoYear);
        selection.IsoWeek.Should().Be(expectedIsoWeek);
        selection.Slot.Name.Should().Be(expectedSlotName);
        selection.WasExplicitOverride.Should().BeFalse();
    }

    [Theory]
    [InlineData("storage-arithmetic", "storage-arithmetic", 1)]
    [InlineData("STORAGE-WINDOW", "storage-window", 0)]
    [InlineData("0", "storage-window", 0)]
    [InlineData("2", "aggregation-geometry", 2)]
    [InlineData("3", "series-generation", 3)]
    public void TryResolve_WithExplicitSlotNameOrIndex_ShouldSelectRequestedSlot(
        string requested,
        string expectedName,
        int expectedIndex)
    {
        var date = new DateTimeOffset(2026, 1, 4, 4, 0, 0, TimeSpan.Zero);

        var ok = WeeklyRotationCatalog.TryResolve(requested, date, out var selection, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
        selection.Should().NotBeNull();
        selection!.Slot.Name.Should().Be(expectedName);
        selection.Slot.Index.Should().Be(expectedIndex);
        selection.WasExplicitOverride.Should().BeTrue();
    }

    [Theory]
    [InlineData("unknown-slot")]
    [InlineData("-1")]
    [InlineData("4")]
    [InlineData("99")]
    public void TryResolve_WithInvalidSlot_ShouldFailWithValidSlotGuidance(string invalidSlot)
    {
        var date = new DateTimeOffset(2026, 1, 4, 4, 0, 0, TimeSpan.Zero);

        var ok = WeeklyRotationCatalog.TryResolve(invalidSlot, date, out var selection, out var error);

        ok.Should().BeFalse();
        selection.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
        error.Should().Contain("storage-window");
        error.Should().Contain("storage-arithmetic");
        error.Should().Contain("aggregation-geometry");
        error.Should().Contain("series-generation");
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

        throw new InvalidOperationException("Could not locate repository root containing Aion.slnx.");
    }
}
