using Aion.Verify.Execution;
using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class StrykerReportParserTest
{
    private static StrykerArithmeticScope CreateAddOperatorScope() =>
        new(
            Sites:
            [
                new StrykerOperatorSite(
                    FilePath: "Internal/Operations/NumericSpanOperations.cs",
                    OperatorName: "AddOperator<T>",
                    StartOffset: 449,
                    EndOffset: 579,
                    StartLine: 16,
                    EndLine: 17,
                    ScalarLine: 16,
                    VectorLine: 17)
            ],
            TriggerPaths: ["src/Aion/TimeSeriesMath.cs"],
            ResolvedWrappers: ["src/Aion/TimeSeriesMath.cs -> Internal/Operations/NumericSpanOperations.cs"],
            ResolutionErrors: []);

    [Fact]
    public void Parse_ShouldSeparateInScopeFromProjectWideCompileErrorsAndRecordConsoleVsJsonDiscrepancy()
    {
        var scope = CreateAddOperatorScope();
        var json = """
            {
              "projectRoot": "C:\\ws\\src\\Aion",
              "schemaVersion": "1",
              "files": {
                "C:\\ws\\src\\Aion\\Internal\\Operations\\NumericSpanOperations.cs": {
                  "mutants": [
                    { "id": "1", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 16, "column": 40 }, "end": { "line": 16, "column": 52 } }, "status": "Killed" },
                    { "id": "2", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 17, "column": 64 }, "end": { "line": 17, "column": 76 } }, "status": "Killed" },
                    { "id": "3", "mutatorName": "Boolean mutation", "replacement": "false", "location": { "start": { "line": 18, "column": 33 }, "end": { "line": 18, "column": 37 } }, "status": "Ignored" }
                  ]
                },
                "C:\\ws\\src\\Aion\\PeriodGeometry.cs": {
                  "mutants": [
                    { "id": "4", "mutatorName": "Equality", "replacement": "!=", "location": { "start": { "line": 10, "column": 1 }, "end": { "line": 10, "column": 3 } }, "status": "CompileError" },
                    { "id": "5", "mutatorName": "Equality", "replacement": "!=", "location": { "start": { "line": 12, "column": 1 }, "end": { "line": 12, "column": 3 } }, "status": "CompileError" }
                  ]
                }
              },
              "testFiles": {
                "C:\\ws\\tests\\Aion.Test\\TimeSeriesMathTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.TimeSeriesMathTest.Add_ShouldWork" },
                    { "id": "t2", "name": "Aion.Test.TimeSeriesMathTest.TheoryAdd" },
                    { "id": "t3", "name": "Aion.Test.TimeSeriesMathTest.TheoryAdd" }
                  ]
                }
              }
            }
            """;

        var console = """
            [16:17:47 INF] Number of tests found: 3 for project C:\ws\src\Aion\Aion.csproj. Initial test run started.
            [16:18:03 INF] 89    mutants got status CompileError. Reason: Mutant caused compile errors
            [16:18:03 INF] 2643  mutants got status Ignored.      Reason: Removed by mutate filter
            """;

        var parsed = StrykerReportParser.Parse(json, console, scope);

        parsed.Killed.Should().Be(2);
        parsed.Survived.Should().Be(0);
        parsed.NoCoverage.Should().Be(0);
        parsed.Timeout.Should().Be(0);
        parsed.CompileErrorInScope.Should().Be(0);
        parsed.CompileErrorProjectWideJson.Should().Be(2);
        parsed.CompileErrorProjectWideConsole.Should().Be(89);
        parsed.ConsoleVsJsonCompileErrorDiscrepancy.Should().Be(87);
        parsed.MissedOperators.Should().BeEmpty();
        parsed.ConsoleDiscoveredTests.Should().Be(3);
        parsed.JsonDiscoveredTests.Should().Be(3);
        parsed.JsonTestMethodCounts["Aion.Test.TimeSeriesMathTest.TheoryAdd"].Should().Be(2);
    }

    [Fact]
    public void Parse_ShouldDetectInScopeCompileErrorSurvivorsUncoveredAndMissedVectorOperator()
    {
        var scope = CreateAddOperatorScope();
        var json = """
            {
              "projectRoot": "/ws/src/Aion",
              "files": {
                "/ws/src/Aion/Internal/Operations/NumericSpanOperations.cs": {
                  "mutants": [
                    { "id": "1", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 16, "column": 40 }, "end": { "line": 16, "column": 52 } }, "status": "Survived" },
                    { "id": "2", "mutatorName": "Arithmetic mutation", "replacement": "left * right", "location": { "start": { "line": 16, "column": 40 }, "end": { "line": 16, "column": 52 } }, "status": "NoCoverage" },
                    { "id": "3", "mutatorName": "Arithmetic mutation", "replacement": "left / right", "location": { "start": { "line": 16, "column": 40 }, "end": { "line": 16, "column": 52 } }, "status": "CompileError" }
                  ]
                }
              },
              "testFiles": {}
            }
            """;

        var parsed = StrykerReportParser.Parse(json, consoleOutput: "", scope);

        parsed.Survived.Should().Be(1);
        parsed.NoCoverage.Should().Be(1);
        parsed.CompileErrorInScope.Should().Be(1);
        parsed.Survivors.Should().ContainSingle(s => s.Line == 16 && s.Kind == "scalar" && s.Replacement == "left - right");
        parsed.Uncovered.Should().ContainSingle(u => u.Line == 16 && u.Kind == "scalar" && u.Replacement == "left * right");
        // Vector line 17 had zero non-ignored mutants generated -> explicitly reported as missed operator!
        parsed.MissedOperators.Should().ContainSingle(m => m.Contains("AddOperator<T>") && m.Contains("vector") && m.Contains("17"));
    }

    [Fact]
    public void ReconcileDiscovery_ShouldMatchTheoryRowMultiplicityWhenTrxIncludesDisplayArguments()
    {
        var trxXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.FactOne" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.TheoryAdd(offset: -65, policy: Intersection)" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.TheoryAdd(offset: 0, policy: UnionWithZero)" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.TheoryAdd(offset: 64, policy: Throw)" outcome="Failed" />
              </Results>
              <ResultSummary outcome="Failed">
                <Counters total="4" executed="4" passed="3" failed="1" error="0" timeout="0" aborted="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;

        var trxDiscovery = TrxReportParser.ParseDiscoveryXml(trxXml);
        trxDiscovery.TotalDiscovered.Should().Be(4);
        trxDiscovery.MethodMultiplicities["Aion.Test.TimeSeriesMathTest.FactOne"].Should().Be(1);
        trxDiscovery.MethodMultiplicities["Aion.Test.TimeSeriesMathTest.TheoryAdd"].Should().Be(3);

        var strykerReport = new StrykerParsedReport(
            Killed: 2,
            Survived: 0,
            NoCoverage: 0,
            IgnoredInScope: 0,
            Timeout: 0,
            RuntimeError: 0,
            CompileErrorInScope: 0,
            CompileErrorProjectWideJson: 0,
            CompileErrorProjectWideConsole: 0,
            ConsoleVsJsonCompileErrorDiscrepancy: 0,
            IgnoredProjectWide: 0,
            ConsoleDiscoveredTests: 4,
            JsonDiscoveredTests: 4,
            JsonTestMethodCounts: new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["Aion.Test.TimeSeriesMathTest.FactOne"] = 1,
                ["Aion.Test.TimeSeriesMathTest.TheoryAdd"] = 3
            },
            Survivors: [],
            Uncovered: [],
            InScopeCompileErrors: [],
            MissedOperators: []);

        var comparison = StrykerReportParser.ReconcileDiscovery(trxDiscovery, strykerReport);

        comparison.IsMatch.Should().BeTrue();
        comparison.BaselineDiscovered.Should().Be(4);
        comparison.ToolConsoleDiscovered.Should().Be(4);
        comparison.ToolJsonDiscovered.Should().Be(4);
        comparison.TheoryMethodsReconciled.Should().Be(1);
        comparison.Mismatches.Should().BeEmpty();
    }

    [Fact]
    public void ReconcileDiscovery_ShouldReportMismatchWhenTheoryRowMultiplicityDiffers()
    {
        var trxDiscovery = new TrxDiscoverySummary(
            TotalDiscovered: 4,
            MethodMultiplicities: new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["Aion.Test.TimeSeriesMathTest.FactOne"] = 1,
                ["Aion.Test.TimeSeriesMathTest.TheoryAdd"] = 3
            });

        var strykerReport = new StrykerParsedReport(
            Killed: 2,
            Survived: 0,
            NoCoverage: 0,
            IgnoredInScope: 0,
            Timeout: 0,
            RuntimeError: 0,
            CompileErrorInScope: 0,
            CompileErrorProjectWideJson: 0,
            CompileErrorProjectWideConsole: 0,
            ConsoleVsJsonCompileErrorDiscrepancy: 0,
            IgnoredProjectWide: 0,
            ConsoleDiscoveredTests: 3,
            JsonDiscoveredTests: 3,
            JsonTestMethodCounts: new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["Aion.Test.TimeSeriesMathTest.FactOne"] = 1,
                ["Aion.Test.TimeSeriesMathTest.TheoryAdd"] = 2
            },
            Survivors: [],
            Uncovered: [],
            InScopeCompileErrors: [],
            MissedOperators: []);

        var comparison = StrykerReportParser.ReconcileDiscovery(trxDiscovery, strykerReport);

        comparison.IsMatch.Should().BeFalse();
        comparison.Mismatches.Should().Contain(m => m.Contains("TheoryAdd") && m.Contains("3") && m.Contains("2"));
    }
}
