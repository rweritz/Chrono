using Aion.Verify.Execution;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class FsCheckHelperTest
{
    [Theory]
    [InlineData("1900857333478832510,12232759081967445215", "1900857333478832510,12232759081967445215")]
    [InlineData("(1900857333478832510, 12232759081967445215)", "1900857333478832510,12232759081967445215")]
    [InlineData("(3929899450073130541,16376607413541137627,3)", "3929899450073130541,16376607413541137627,3")]
    [InlineData("42, 99, 0", "42,99,0")]
    public void TryNormalizeSeed_ShouldAcceptValidFsCheckReplayFormats(string raw, string expected)
    {
        var ok = FsCheckHelper.TryNormalizeSeed(raw, out var normalized, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
        normalized.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]
    [InlineData("1,2,3,4")]
    [InlineData("abc,123")]
    [InlineData("123,456,-1")]
    public void TryNormalizeSeed_ShouldRejectInvalidReplayFormats(string raw)
    {
        var ok = FsCheckHelper.TryNormalizeSeed(raw, out var normalized, out var error);

        ok.Should().BeFalse();
        normalized.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void GenerateRandomSeed_ShouldProduceValidNormalizedSeedWithOddGamma()
    {
        var seed = FsCheckHelper.GenerateRandomSeed();

        FsCheckHelper.TryNormalizeSeed(seed, out var normalized, out var error).Should().BeTrue();
        error.Should().BeNull();
        normalized.Should().Be(seed);
        var parts = seed.Split(',');
        parts.Should().HaveCount(2);
        ulong.Parse(parts[1]).Should().Match(g => (g & 1UL) == 1UL);
    }

    [Fact]
    public void ExtractFailureDetails_ShouldParseTrxSeedShrinksAndMinimizedCounterexample()
    {
        const string trxXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Aion.Test.StorageHistoryPropertyTest.GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs" outcome="Failed">
                  <Output>
                    <ErrorInfo>
                      <Message>FsCheck.PropertyFailedException :
            Falsifiable, after 2 tests (5 shrinks) (1900857333478832510,12232759081967445215)
            Last step was invoked with size of 3 and seed of (3929899450073130541,16376607413541137627):
            Original:
            Left=[set(0)=10, set(63)=0]; Right=[remove(64)]
            Shrunk:
            Left=[]; Right=[remove(0)]
            with exception:
            System.IndexOutOfRangeException: Index was outside the bounds of the array.</Message>
                    </ErrorInfo>
                  </Output>
                </UnitTestResult>
              </Results>
              <ResultSummary outcome="Failed">
                <Counters total="22" executed="22" passed="21" failed="1" error="0" timeout="0" aborted="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;

        var parsed = FsCheckHelper.ExtractFailureDetails(trxXml, stdOut: null, stdErr: null);

        parsed.Should().NotBeNull();
        parsed!.TestsBeforeFailure.Should().Be(2);
        parsed.Shrinks.Should().Be(5);
        parsed.ReportedRunSeed.Should().Be("1900857333478832510,12232759081967445215");
        parsed.FailingStepSeed.Should().Be("3929899450073130541,16376607413541137627,3");
        parsed.MinimizedCounterexample.Should().Be("Left=[]; Right=[remove(0)]");
    }

    [Fact]
    public void ExtractFailureDetails_WhenNoShrunkSection_ShouldFallBackToOriginalCounterexample()
    {
        const string stdout = """
            Falsifiable, after 1 test (0 shrinks) (18341454676641749223,13812677897226718181)
            Last step was invoked with size of 2 and seed of (2453295027977040114,17902583594171940907):
            Original:
            Left=[set(0)=0]; Right=[set(1)=0]
            with exception:
            Xunit.Sdk.XunitException: Expected empty intersection
            """;

        var parsed = FsCheckHelper.ExtractFailureDetails(trxXml: null, stdOut: stdout, stdErr: null);

        parsed.Should().NotBeNull();
        parsed!.TestsBeforeFailure.Should().Be(1);
        parsed.Shrinks.Should().Be(0);
        parsed.ReportedRunSeed.Should().Be("18341454676641749223,13812677897226718181");
        parsed.FailingStepSeed.Should().Be("2453295027977040114,17902583594171940907,2");
        parsed.MinimizedCounterexample.Should().Be("Left=[set(0)=0]; Right=[set(1)=0]");
    }

    [Fact]
    public void BuildReplayCommands_ShouldIncludeDirectDotnetTestAndWeeklyVerifyCommands()
    {
        var commands = FsCheckHelper.BuildReplayCommands(
            rotationSlotName: "storage-arithmetic",
            sampleCount: 500,
            runSeed: "1900857333478832510,12232759081967445215",
            failingStepSeed: "3929899450073130541,16376607413541137627,3");

        commands.Should().Contain(c =>
            c.Contains("AION_FSCHECK_MAX_TEST=500", StringComparison.Ordinal) &&
            c.Contains("AION_FSCHECK_REPLAY=\"1900857333478832510,12232759081967445215\"", StringComparison.Ordinal) &&
            c.Contains("StorageHistoryPropertyTest", StringComparison.Ordinal));
        commands.Should().Contain(c =>
            c.Contains("Aion.Verify.dll weekly", StringComparison.Ordinal) &&
            c.Contains("--rotation-slot storage-arithmetic", StringComparison.Ordinal) &&
            c.Contains("--fscheck-samples 500", StringComparison.Ordinal) &&
            c.Contains("--fscheck-seed \"1900857333478832510,12232759081967445215\"", StringComparison.Ordinal));
        commands.Should().Contain(c =>
            c.Contains("AION_FSCHECK_REPLAY=\"3929899450073130541,16376607413541137627,3\"", StringComparison.Ordinal));
    }
}
