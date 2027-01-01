using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class CliOptionsTest
{
    [Fact]
    public void Parse_ShouldAcceptFocusedModeWithExplicitProjectAndFilter()
    {
        var result = CliOptions.Parse([
            "focused",
            "--project", "tests/Aion.Test/Aion.Test.csproj",
            "--filter", "FullyQualifiedName~LeanReferenceTest"
        ]);

        result.IsHelp.Should().BeFalse();
        result.Error.Should().BeNull();
        result.Focused.Should().NotBeNull();
        result.Focused!.ProjectPath.Should().Be("tests/Aion.Test/Aion.Test.csproj");
        result.Focused.Filter.Should().Be("FullyQualifiedName~LeanReferenceTest");
        result.Focused.Restore.Should().BeFalse();
        result.Focused.RepositoryRoot.Should().BeNull();
    }

    [Fact]
    public void Parse_ShouldAcceptEqualsSyntaxRepoAndRestoreFlag()
    {
        var result = CliOptions.Parse([
            "focused",
            "--project=tests/Aion.Test/Aion.Test.csproj",
            "--filter=FullyQualifiedName~TimeSeriesTest",
            "--repo", "C:\\repo",
            "--restore"
        ]);

        result.Error.Should().BeNull();
        result.Focused!.ProjectPath.Should().Be("tests/Aion.Test/Aion.Test.csproj");
        result.Focused.Filter.Should().Be("FullyQualifiedName~TimeSeriesTest");
        result.Focused.RepositoryRoot.Should().Be("C:\\repo");
        result.Focused.Restore.Should().BeTrue();
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("focused", "--help")]
    public void Parse_ShouldRecognizeHelpFlags(params string[] args)
    {
        var result = CliOptions.Parse(args);

        result.IsHelp.Should().BeTrue();
        result.Error.Should().BeNull();
    }

    [Fact]
    public void Parse_ShouldRejectMissingProjectOrFilter()
    {
        var missingFilter = CliOptions.Parse(["focused", "--project", "tests/Aion.Test/Aion.Test.csproj"]);
        missingFilter.Error.Should().Contain("--filter");

        var missingProject = CliOptions.Parse(["focused", "--filter", "FullyQualifiedName~Foo"]);
        missingProject.Error.Should().Contain("--project");

        var blankFilter = CliOptions.Parse(["focused", "--project", "tests/Aion.Test/Aion.Test.csproj", "--filter", "   "]);
        blankFilter.Error.Should().Contain("--filter");
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("bogus")]
    public void Parse_ShouldReportUnknownMode(string mode)
    {
        var result = CliOptions.Parse([mode]);

        result.Error.Should().NotBeNullOrWhiteSpace();
        result.Error.Should().Contain("focused");
        result.Error.Should().Contain("standard");
        result.Error.Should().Contain("full");
        result.Error.Should().Contain("mutation");
    }

    [Fact]
    public void Parse_ShouldAcceptMutationModeWithDefaults()
    {
        var result = CliOptions.Parse(["mutation"]);

        result.IsHelp.Should().BeFalse();
        result.Error.Should().BeNull();
        result.Focused.Should().BeNull();
        result.Standard.Should().BeNull();
        result.Full.Should().BeNull();
        result.Mutation.Should().NotBeNull();
        result.Mutation!.BaseRef.Should().BeNull();
        result.Mutation.Targets.Should().BeEmpty();
        result.Mutation.RepositoryRoot.Should().BeNull();
        result.Mutation.KnownFailures.Should().BeEmpty();
        result.Mutation.MutationOutputDirectory.Should().BeNull();
        result.Mutation.MutationTimeoutSeconds.Should().BeNull();
        result.Output.Format.Should().Be(ReportOutputFormat.Console);
        result.Output.JsonPath.Should().BeNull();
        result.Output.SummaryPath.Should().BeNull();
    }

    [Fact]
    public void Parse_ShouldAcceptMutationModeOptionsAndSummaryPath()
    {
        var result = CliOptions.Parse([
            "mutation",
            "--base", "origin/main",
            "--target", "src/Aion/Internal/Storage/SlotWindow.cs:115-129",
            "--target=src/Aion/TimeSeriesMath.cs",
            "--repo=C:\\repo",
            "--known-failure", "CalendarTest.CaseA",
            "--mutation-output", "artifacts/mutation-advisory",
            "--mutation-timeout", "180",
            "--json", "artifacts/mutation-advisory/verify-report.json",
            "--summary", "artifacts/mutation-advisory/summary.md"
        ]);

        result.Error.Should().BeNull();
        result.Mutation.Should().NotBeNull();
        result.Mutation!.BaseRef.Should().Be("origin/main");
        result.Mutation.Targets.Should().Equal(
            "src/Aion/Internal/Storage/SlotWindow.cs:115-129",
            "src/Aion/TimeSeriesMath.cs");
        result.Mutation.RepositoryRoot.Should().Be("C:\\repo");
        result.Mutation.KnownFailures.Should().Equal("CalendarTest.CaseA");
        result.Mutation.MutationOutputDirectory.Should().Be("artifacts/mutation-advisory");
        result.Mutation.MutationTimeoutSeconds.Should().Be(180);
        result.Output.JsonPath.Should().Be("artifacts/mutation-advisory/verify-report.json");
        result.Output.SummaryPath.Should().Be("artifacts/mutation-advisory/summary.md");
    }

    [Fact]
    public void Parse_ShouldAcceptSummaryOptionInAllModesAndRejectBlankSummary()
    {
        var standard = CliOptions.Parse(["standard", "--summary=out/summary.md"]);
        standard.Error.Should().BeNull();
        standard.Output.SummaryPath.Should().Be("out/summary.md");

        var full = CliOptions.Parse(["full", "--summary", "out/full.md"]);
        full.Error.Should().BeNull();
        full.Output.SummaryPath.Should().Be("out/full.md");

        var focused = CliOptions.Parse([
            "focused",
            "--project", "tests/Aion.Test/Aion.Test.csproj",
            "--filter", "FullyQualifiedName~Foo",
            "--summary", "out/focused.md"
        ]);
        focused.Error.Should().BeNull();
        focused.Output.SummaryPath.Should().Be("out/focused.md");

        CliOptions.Parse(["mutation", "--summary", "   "]).Error.Should().Contain("--summary");
        CliOptions.Parse(["mutation", "--mutation-timeout", "0"]).Error.Should().Contain("--mutation-timeout");
        CliOptions.Parse(["mutation", "--base", "  "]).Error.Should().Contain("--base");
        CliOptions.Parse(["mutation", "--target", "  "]).Error.Should().Contain("--target");
        CliOptions.Parse(["mutation", "--bogus"]).Error.Should().Contain("--bogus");
    }

    [Fact]
    public void Parse_ShouldAcceptStandardModeWithDefaults()
    {
        var result = CliOptions.Parse(["standard"]);

        result.IsHelp.Should().BeFalse();
        result.Error.Should().BeNull();
        result.Focused.Should().BeNull();
        result.Full.Should().BeNull();
        result.Standard.Should().NotBeNull();
        result.Standard!.BaseRef.Should().BeNull();
        result.Standard.Targets.Should().BeEmpty();
        result.Standard.RepositoryRoot.Should().BeNull();
        result.Standard.Restore.Should().BeFalse();
        result.Standard.VerifyDocPackages.Should().BeFalse();
        result.Standard.KnownFailures.Should().BeEmpty();
        result.Output.Format.Should().Be(ReportOutputFormat.Console);
        result.Output.JsonPath.Should().BeNull();
    }

    [Fact]
    public void Parse_ShouldAcceptStandardModeOptionsIncludingTargetsBaseAndJson()
    {
        var result = CliOptions.Parse([
            "standard",
            "--base", "origin/main",
            "--target", "src/Aion/TimeSeries.cs",
            "--target=src/Aion/Internal/Storage/SlotWindow.cs",
            "--repo=C:\\repo",
            "--restore",
            "--verify-doc-packages",
            "--known-failure", "CalendarTest.CaseA",
            "--json", "artifacts/verify.json",
            "--format", "json"
        ]);

        result.Error.Should().BeNull();
        result.Standard.Should().NotBeNull();
        result.Standard!.BaseRef.Should().Be("origin/main");
        result.Standard.Targets.Should().Equal("src/Aion/TimeSeries.cs", "src/Aion/Internal/Storage/SlotWindow.cs");
        result.Standard.RepositoryRoot.Should().Be("C:\\repo");
        result.Standard.Restore.Should().BeTrue();
        result.Standard.VerifyDocPackages.Should().BeTrue();
        result.Standard.KnownFailures.Should().Equal("CalendarTest.CaseA");
        result.Output.JsonPath.Should().Be("artifacts/verify.json");
        result.Output.Format.Should().Be(ReportOutputFormat.Json);
    }

    [Fact]
    public void Parse_ShouldSupportJsonAndFormatOptionsInFocusedAndFullModes()
    {
        var focused = CliOptions.Parse([
            "focused",
            "--project", "tests/Aion.Test/Aion.Test.csproj",
            "--filter", "FullyQualifiedName~LeanReferenceTest",
            "--json", "-"
        ]);
        focused.Error.Should().BeNull();
        focused.Output.JsonPath.Should().Be("-");
        focused.Output.Format.Should().Be(ReportOutputFormat.Json);

        var full = CliOptions.Parse([
            "full",
            "--json=out/full-report.json"
        ]);
        full.Error.Should().BeNull();
        full.Output.JsonPath.Should().Be("out/full-report.json");
        full.Output.Format.Should().Be(ReportOutputFormat.Console);
    }

    [Fact]
    public void Parse_ShouldRejectInvalidStandardOptionsAndUnknownFormat()
    {
        CliOptions.Parse(["standard", "--base", "  "]).Error.Should().Contain("--base");
        CliOptions.Parse(["standard", "--target", "  "]).Error.Should().Contain("--target");
        CliOptions.Parse(["standard", "--json", "  "]).Error.Should().Contain("--json");
        CliOptions.Parse(["standard", "--format", "xml"]).Error.Should().Contain("--format");
        CliOptions.Parse(["standard", "--bogus"]).Error.Should().Contain("--bogus");
    }

    [Fact]
    public void Parse_ShouldAcceptFullModeWithDefaults()
    {
        var result = CliOptions.Parse(["full"]);

        result.IsHelp.Should().BeFalse();
        result.Error.Should().BeNull();
        result.Focused.Should().BeNull();
        result.Full.Should().NotBeNull();
        result.Full!.RepositoryRoot.Should().BeNull();
        result.Full.VerifyDocPackages.Should().BeFalse();
        result.Full.KnownFailures.Should().BeEmpty();
    }

    [Fact]
    public void Parse_ShouldAcceptFullModeOptions()
    {
        var result = CliOptions.Parse([
            "full",
            "--repo=C:\\repo",
            "--verify-doc-packages",
            "--known-failure", "CalendarTest.CaseA",
            "--known-failure=CalendarTest.CaseB"
        ]);

        result.Error.Should().BeNull();
        result.Full.Should().NotBeNull();
        result.Full!.RepositoryRoot.Should().Be("C:\\repo");
        result.Full.VerifyDocPackages.Should().BeTrue();
        result.Full.KnownFailures.Should().Equal("CalendarTest.CaseA", "CalendarTest.CaseB");
    }

    [Fact]
    public void Parse_ShouldRejectUnknownOptionOrBlankKnownFailureInFullMode()
    {
        var unknown = CliOptions.Parse(["full", "--bogus"]);
        unknown.Error.Should().Contain("--bogus");

        var blankKnown = CliOptions.Parse(["full", "--known-failure", "   "]);
        blankKnown.Error.Should().Contain("--known-failure");
    }

    [Fact]
    public void Parse_ShouldAcceptMutationOptionsInStandardAndFullModes()
    {
        var standard = CliOptions.Parse([
            "standard",
            "--mutation-output", "artifacts/mut-out",
            "--mutation-timeout", "120"
        ]);
        standard.Error.Should().BeNull();
        standard.Standard!.MutationOutputDirectory.Should().Be("artifacts/mut-out");
        standard.Standard.MutationTimeoutSeconds.Should().Be(120);

        var full = CliOptions.Parse([
            "full",
            "--target", "src/Aion/Internal/Storage/SlotWindow.cs:115-129",
            "--mutation-output=artifacts/full-mut",
            "--mutation-timeout=180"
        ]);
        full.Error.Should().BeNull();
        full.Full!.Targets.Should().Equal("src/Aion/Internal/Storage/SlotWindow.cs:115-129");
        full.Full.MutationOutputDirectory.Should().Be("artifacts/full-mut");
        full.Full.MutationTimeoutSeconds.Should().Be(180);

        CliOptions.Parse(["standard", "--mutation-timeout", "0"]).Error.Should().Contain("--mutation-timeout");
        CliOptions.Parse(["full", "--mutation-timeout", "abc"]).Error.Should().Contain("--mutation-timeout");
    }

    [Fact]
    public void Parse_ShouldAcceptWeeklyModeWithDefaults()
    {
        var result = CliOptions.Parse(["weekly"]);

        result.IsHelp.Should().BeFalse();
        result.Error.Should().BeNull();
        result.Focused.Should().BeNull();
        result.Standard.Should().BeNull();
        result.Full.Should().BeNull();
        result.Mutation.Should().BeNull();
        result.Weekly.Should().NotBeNull();
        result.Weekly!.RotationSlot.Should().BeNull();
        result.Weekly.FsCheckSamples.Should().Be(500);
        result.Weekly.FsCheckSeed.Should().BeNull();
        result.Weekly.RepositoryRoot.Should().BeNull();
        result.Weekly.KnownFailures.Should().BeEmpty();
        result.Weekly.MutationOutputDirectory.Should().BeNull();
        result.Weekly.MutationTimeoutSeconds.Should().BeNull();
        result.Output.Format.Should().Be(ReportOutputFormat.Console);
        result.Output.JsonPath.Should().BeNull();
        result.Output.SummaryPath.Should().BeNull();
    }

    [Fact]
    public void Parse_ShouldAcceptWeeklyModeOptions()
    {
        var result = CliOptions.Parse([
            "weekly",
            "--rotation-slot", "storage-arithmetic",
            "--fscheck-samples", "750",
            "--fscheck-seed", "(1900857333478832510, 12232759081967445215)",
            "--repo=C:\\repo",
            "--known-failure", "CalendarContractTest",
            "--mutation-output", "artifacts/weekly-verification",
            "--mutation-timeout", "180",
            "--json", "artifacts/weekly-verification/verify-report.json",
            "--summary", "artifacts/weekly-verification/summary.md"
        ]);

        result.Error.Should().BeNull();
        result.Weekly.Should().NotBeNull();
        result.Weekly!.RotationSlot.Should().Be("storage-arithmetic");
        result.Weekly.FsCheckSamples.Should().Be(750);
        result.Weekly.FsCheckSeed.Should().Be("1900857333478832510,12232759081967445215");
        result.Weekly.RepositoryRoot.Should().Be("C:\\repo");
        result.Weekly.KnownFailures.Should().Equal("CalendarContractTest");
        result.Weekly.MutationOutputDirectory.Should().Be("artifacts/weekly-verification");
        result.Weekly.MutationTimeoutSeconds.Should().Be(180);
        result.Output.JsonPath.Should().Be("artifacts/weekly-verification/verify-report.json");
        result.Output.SummaryPath.Should().Be("artifacts/weekly-verification/summary.md");
    }

    [Fact]
    public void Parse_ShouldRejectInvalidWeeklyOptions()
    {
        CliOptions.Parse(["weekly", "--rotation-slot", "  "]).Error.Should().Contain("--rotation-slot");
        CliOptions.Parse(["weekly", "--fscheck-samples", "0"]).Error.Should().Contain("--fscheck-samples");
        CliOptions.Parse(["weekly", "--fscheck-samples", "10001"]).Error.Should().Contain("--fscheck-samples");
        CliOptions.Parse(["weekly", "--fscheck-samples", "abc"]).Error.Should().Contain("--fscheck-samples");
        CliOptions.Parse(["weekly", "--fscheck-seed", "not-a-seed"]).Error.Should().Contain("--fscheck-seed");
        CliOptions.Parse(["weekly", "--mutation-timeout", "0"]).Error.Should().Contain("--mutation-timeout");
        CliOptions.Parse(["weekly", "--bogus"]).Error.Should().Contain("--bogus");
    }
}
