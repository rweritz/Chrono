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
    [InlineData("standard")]
    [InlineData("mutation")]
    [InlineData("unknown")]
    public void Parse_ShouldReportUnavailableOrUnknownMode(string mode)
    {
        var result = CliOptions.Parse([mode]);

        result.Error.Should().NotBeNullOrWhiteSpace();
        result.Error.Should().Contain("focused");
        result.Error.Should().Contain("full");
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
}
