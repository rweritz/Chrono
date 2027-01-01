using Aion.Verify.Models;
using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class ChangeImpactSelectorTest
{
    private static GitChangeSet VerifiedChanges(params string[] files) =>
        new(
            BaseRef: "origin/main",
            MergeBase: "4b31af842c26618893024009b1e1ea2519cf9cac",
            IsMergeBaseVerified: true,
            MergeBaseError: null,
            CommittedFiles: files,
            StagedFiles: [],
            UnstagedFiles: [],
            UntrackedFiles: [],
            AllChangedFiles: files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray());

    [Fact]
    public void Select_ForCoreInternalStorageChange_ShouldSelectCoreDependentsAndMutationTargetsWithoutPackageConsumers()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("src/Aion/Internal/Storage/SlotWindow.cs"),
            explicitTargets: []);

        plan.IsEmptyDiff.Should().BeFalse();
        plan.HasUnverifiedMergeBase.Should().BeFalse();
        plan.Broadened.Should().BeFalse();
        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeFalse();
        plan.RunPackageConsumers.Should().BeFalse();
        plan.RunDocs.Should().BeFalse();
        plan.RunLean.Should().BeFalse();
        plan.CoreChanged.Should().BeTrue();
        plan.GenericArithmeticChanged.Should().BeTrue();

        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.Test/Aion.Test.csproj",
            "tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj",
            "tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj",
            "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj",
            "tests/Aion.Formulas.Test/Aion.Formulas.Test.csproj",
            "tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj"
        ]);
        plan.SelectedTestProjects.Single(t => t.ProjectPath == "tests/Aion.Test/Aion.Test.csproj").Filter.Should().BeNull();
        plan.Reasons.Should().Contain(r => r.CheckName == "test:Aion.Test" && r.Reason.Contains("properties", StringComparison.OrdinalIgnoreCase));
        plan.Reasons.Should().Contain(r => r.CheckName == "test:Aion.NodaTime.Assertions.Test" && r.Reason.Contains("ADR 0006", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Select_ForCorePublicSurfaceChange_ShouldAlsoSelectPackAndPackageConsumers()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("src/Aion/TimeSeriesMath.cs"),
            explicitTargets: []);

        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.CoreChanged.Should().BeTrue();
        plan.GenericArithmeticChanged.Should().BeTrue();
    }

    [Fact]
    public void Select_ForNodaTimeChange_ShouldPreserveTimestampContractsAndAdr0006Parity()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("src/Aion.NodaTime/NodaTimeSeries.cs"),
            explicitTargets: []);

        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj",
            "tests/Aion.Test/Aion.Test.csproj",
            "tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj",
            "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj",
            "tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj"
        ]);
        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().NotContain("tests/Aion.Formulas.Test/Aion.Formulas.Test.csproj");
    }

    [Theory]
    [InlineData("src/Aion.Assertions/TimeSeriesAssertions.cs")]
    [InlineData("src/Aion.NodaTime.Assertions/NodaTimeSeriesAssertions.cs")]
    public void Select_ForAssertionPackageChange_ShouldSelectBothPost170AssertionSuitesAndCoreConsumers(string changedFile)
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(changedFile), explicitTargets: []);

        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj",
            "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj",
            "tests/Aion.Test/Aion.Test.csproj",
            "tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj"
        ]);
        plan.Reasons.Should().Contain(r => r.CheckName == "test:Aion.NodaTime.Assertions.Test" && r.Reason.Contains("ADR 0006", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Select_ForSharedContracts_ShouldSelectBothNativeAndNodaTimeSuites()
    {
        var calendarPlan = ChangeImpactSelector.Select(
            VerifiedChanges("tests/Shared/CalendarContractTest.cs"),
            explicitTargets: []);

        calendarPlan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.Test/Aion.Test.csproj",
            "tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj",
            "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj"
        ]);

        var assertionPlan = ChangeImpactSelector.Select(
            VerifiedChanges("tests/Shared/StaticAssertionContractTest.cs"),
            explicitTargets: []);

        assertionPlan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj",
            "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj"
        ]);
    }

    [Fact]
    public void Select_ForFormulasChange_ShouldSelectFormulasAndDependentPostgresTests()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("src/Aion.Formulas/FormulaEngine.cs"),
            explicitTargets: []);

        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().BeEquivalentTo(
        [
            "tests/Aion.Formulas.Test/Aion.Formulas.Test.csproj",
            "tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj"
        ]);
    }

    [Theory]
    [InlineData("src/Aion.EntityFrameworkCore.PostgreSQL/TimeSeriesDbContext.cs", true)]
    [InlineData("examples/PostgreSQL/Program.cs", false)]
    public void Select_ForPostgresChanges_ShouldSelectPostgresTestsAndStorageExample(string changedFile, bool expectPack)
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(changedFile), explicitTargets: []);

        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPostgresExample.Should().BeTrue();
        plan.RunPack.Should().Be(expectPack);
        plan.RunPackageConsumers.Should().Be(expectPack);
        plan.SelectedTestProjects.Select(t => t.ProjectPath).Should().Equal(
            "tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj");
    }

    [Fact]
    public void Select_ForVerificationChange_ShouldSelectLeanBuildVectorsAndFilteredLeanReferenceTest()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("verification/Aion/Arithmetic.lean"),
            explicitTargets: []);

        plan.RunLean.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeTrue();
        plan.SelectedTestProjects.Should().ContainSingle();
        plan.SelectedTestProjects[0].ProjectPath.Should().Be("tests/Aion.Test/Aion.Test.csproj");
        plan.SelectedTestProjects[0].Filter.Should().Be("FullyQualifiedName~LeanReferenceTest");

        var combinedPlan = ChangeImpactSelector.Select(
            VerifiedChanges("verification/Aion/Arithmetic.lean", "src/Aion/Internal/Storage/SlotWindow.cs"),
            explicitTargets: []);
        combinedPlan.SelectedTestProjects.Single(t => t.ProjectPath == "tests/Aion.Test/Aion.Test.csproj").Filter.Should().BeNull();
    }

    [Theory]
    [InlineData("docs/users/getting-started.md")]
    [InlineData("src/Aion.NodaTime/README.md")]
    public void Select_ForDocsOrPackageReadmeChange_ShouldSelectDocsWithoutSolutionTests(string changedFile)
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(changedFile), explicitTargets: []);

        plan.RunDocs.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeFalse();
        plan.SelectedTestProjects.Should().BeEmpty();
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("scripts/check_ci.py")]
    [InlineData("release-please-config.json")]
    public void Select_ForCiConfigChange_ShouldSelectConfigurationCheck(string changedFile)
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(changedFile), explicitTargets: []);

        plan.RunConfiguration.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeFalse();
    }

    [Theory]
    [InlineData("scripts/verify-packages.sh")]
    [InlineData("examples/PackageContracts/Native.cs")]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Packages.props")]
    [InlineData("src/Aion/Aion.csproj")]
    public void Select_ForPackagingOrBuildPropsChange_ShouldRestorePackConsumersAndBroadenSolutionTests(string changedFile)
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(changedFile), explicitTargets: []);

        plan.RunRestore.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.SelectedTestProjects.Should().HaveCount(6);
    }

    [Fact]
    public void Select_ForTestOnlyEditWithExplicitTarget_ShouldApplyTargetProductionImpactAndRecordReasons()
    {
        var withoutTarget = ChangeImpactSelector.Select(
            VerifiedChanges("tests/Aion.Test/TimeSeriesTest.cs"),
            explicitTargets: []);

        withoutTarget.TestOnlyChanges.Should().BeTrue();
        withoutTarget.CoreChanged.Should().BeFalse();
        withoutTarget.SelectedTestProjects.Select(t => t.ProjectPath).Should().Equal("tests/Aion.Test/Aion.Test.csproj");

        var withTarget = ChangeImpactSelector.Select(
            VerifiedChanges("tests/Aion.Test/TimeSeriesTest.cs"),
            explicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs"]);

        withTarget.TestOnlyChanges.Should().BeTrue();
        withTarget.CoreChanged.Should().BeTrue();
        withTarget.GenericArithmeticChanged.Should().BeTrue();
        withTarget.ExplicitTargets.Should().Equal("src/Aion/Internal/Storage/SlotWindow.cs");
        withTarget.SelectedTestProjects.Should().HaveCount(6);
        withTarget.Reasons.Should().Contain(r =>
            r.CheckName == "test:Aion.NodaTime.Assertions.Test" &&
            r.TriggeredBy.Contains("--target:src/Aion/Internal/Storage/SlotWindow.cs"));
    }

    [Fact]
    public void Select_ForExplicitTargetWithLineRange_ShouldClassifyUnderlyingCoreFileWithoutBroadening()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("tests/Aion.Test/TimeSeriesTest.cs"),
            explicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"]);

        plan.Broadened.Should().BeFalse();
        plan.UnmappedFiles.Should().BeEmpty();
        plan.CoreChanged.Should().BeTrue();
        plan.ExplicitTargets.Should().Equal("src/Aion/Internal/Storage/SlotWindow.cs:115-129");
    }

    [Fact]
    public void Select_ForAmbiguousOrUnmappedFile_ShouldBroadenSafelyAndRecordUnmappedFiles()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("custom-repo-file.config"),
            explicitTargets: []);

        plan.Broadened.Should().BeTrue();
        plan.UnmappedFiles.Should().Equal("custom-repo-file.config");
        plan.RunConfiguration.Should().BeTrue();
        plan.RunRestore.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeTrue();
        plan.RunPack.Should().BeTrue();
        plan.RunPackageConsumers.Should().BeTrue();
        plan.RunLean.Should().BeTrue();
        plan.RunPostgresExample.Should().BeTrue();
        plan.RunDocs.Should().BeTrue();
        plan.SelectedTestProjects.Should().HaveCount(6);
    }

    [Fact]
    public void Select_ForEmptyDiffWithoutTargets_ShouldFlagEmptyDiffAndNeverSelectChecks()
    {
        var plan = ChangeImpactSelector.Select(VerifiedChanges(), explicitTargets: []);

        plan.IsEmptyDiff.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeFalse();
        plan.SelectedTestProjects.Should().BeEmpty();
        plan.SummaryReason.Should().Contain("No changes");
    }

    [Fact]
    public void Select_ForUnverifiedMergeBase_ShouldFlagUnverifiedMergeBase()
    {
        var unverified = new GitChangeSet(
            BaseRef: "origin/main",
            MergeBase: null,
            IsMergeBaseVerified: false,
            MergeBaseError: "Could not verify base ref 'origin/main'.",
            CommittedFiles: [],
            StagedFiles: [],
            UnstagedFiles: [],
            UntrackedFiles: [],
            AllChangedFiles: []);

        var plan = ChangeImpactSelector.Select(unverified, explicitTargets: []);

        plan.HasUnverifiedMergeBase.Should().BeTrue();
        plan.SummaryReason.Should().Contain("merge base");
    }

    [Fact]
    public void Select_ForVerifyToolingChange_ShouldSelectVerifyToolTests()
    {
        var plan = ChangeImpactSelector.Select(
            VerifiedChanges("tools/Aion.Verify/Selection/ChangeImpactSelector.cs"),
            explicitTargets: []);

        plan.RunVerifyToolTests.Should().BeTrue();
        plan.RunSolutionBuild.Should().BeFalse();
        plan.Reasons.Should().Contain(r => r.CheckName == "test:Aion.Verify.Test");
    }
}
