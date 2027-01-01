using Aion.Verify.Execution;
using Aion.Verify.Models;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class TrxReportParserTest
{
    [Fact]
    public void ParseXml_ShouldExtractDiscoveredPassedFailedSkippedAndFailedNames()
    {
        const string trx = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="1" name="run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Sample.MathTest.Add_Works(a: 1, b: 2)" outcome="Passed" />
                <UnitTestResult testName="Sample.MathTest.Add_Works(a: 3, b: 4)" outcome="Passed" />
                <UnitTestResult testName="Sample.MathTest.Remove_Boundary" outcome="Failed">
                  <Output>
                    <ErrorInfo>
                      <Message>Expected 1 to be 2.</Message>
                    </ErrorInfo>
                  </Output>
                </UnitTestResult>
                <UnitTestResult testName="Sample.MathTest.Pending_Case" outcome="NotExecuted" />
              </Results>
              <ResultSummary outcome="Failed">
                <Counters total="4" executed="3" passed="2" failed="1" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="1" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
              </ResultSummary>
            </TestRun>
            """;

        var parsed = TrxReportParser.ParseXml(trx);

        parsed.Counts.Should().Be(new TestCounts(
            Discovered: 4,
            Passed: 2,
            Failed: 1,
            Skipped: 1));
        parsed.FailedTests.Should().ContainSingle()
            .Which.Should().Contain("Sample.MathTest.Remove_Boundary");
        parsed.TestNames.Should().Equal(
            "Sample.MathTest.Add_Works(a: 1, b: 2)",
            "Sample.MathTest.Add_Works(a: 3, b: 4)",
            "Sample.MathTest.Remove_Boundary",
            "Sample.MathTest.Pending_Case");
    }

    [Fact]
    public void ParseXml_ShouldReturnZeroCountsForEmptyTestRun()
    {
        const string trx = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="2" name="empty" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results />
              <ResultSummary outcome="Completed">
                <Counters total="0" executed="0" passed="0" failed="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;

        var parsed = TrxReportParser.ParseXml(trx);

        parsed.Counts.Should().Be(new TestCounts(Discovered: 0, Passed: 0, Failed: 0, Skipped: 0));
        parsed.FailedTests.Should().BeEmpty();
    }

    [Fact]
    public void ParseXml_ShouldCountSkippedTestsWhenVstestLeavesNotExecutedZero()
    {
        const string trx = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="4" name="skipped" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Sample.MathTest.Skipped_Case" outcome="NotExecuted" />
              </Results>
              <ResultSummary outcome="Completed">
                <Counters total="1" executed="0" passed="0" failed="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;

        var parsed = TrxReportParser.ParseXml(trx);

        parsed.Counts.Should().Be(new TestCounts(Discovered: 1, Passed: 0, Failed: 0, Skipped: 1));
    }

    [Fact]
    public void ParseXml_ShouldThrowFormatExceptionWhenCountersAreMissing()
    {
        const string trx = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="3" name="broken" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results />
            </TestRun>
            """;

        Action act = () => TrxReportParser.ParseXml(trx);

        act.Should().Throw<FormatException>();
    }
}
