using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class MutatoReportParserTest
{
    [Fact]
    public void ParseJson_ShouldClassifyAllMutantOutcomesNormalizePathsAndExtractTestIdentities()
    {
        const string json = """
            {
              "schemaVersion": "1",
              "thresholds": { "high": 80, "low": 60 },
              "files": {
                "C:\\repo\\artifacts\\stage\\src\\Aion\\Internal\\Storage\\SlotWindow.cs": {
                  "language": "cs",
                  "source": "",
                  "mutants": [
                    {
                      "id": "1",
                      "mutatorName": "Arithmetic",
                      "replacement": "slot + _startSlot",
                      "description": "- -> +",
                      "status": "Killed",
                      "statusReason": "warm lane: Aion.Test.TimeSeriesTest.FloorTo — XunitException",
                      "location": { "start": { "line": 117, "column": 23 }, "end": { "line": 117, "column": 40 } }
                    },
                    {
                      "id": "2",
                      "mutatorName": "Comparison",
                      "replacement": "(ulong)index64 > (ulong)_length",
                      "description": ">= -> >",
                      "status": "Survived",
                      "location": { "start": { "line": 118, "column": 13 }, "end": { "line": 118, "column": 45 } }
                    },
                    {
                      "id": "3",
                      "mutatorName": "Boolean",
                      "replacement": "true",
                      "description": "false -> true",
                      "status": "NoCoverage",
                      "location": { "start": { "line": 119, "column": 20 }, "end": { "line": 119, "column": 25 } }
                    },
                    {
                      "id": "4",
                      "mutatorName": "Comparison",
                      "replacement": "false",
                      "description": "ignored mutant",
                      "status": "Ignored",
                      "location": { "start": { "line": 120, "column": 1 }, "end": { "line": 120, "column": 5 } }
                    },
                    {
                      "id": "5",
                      "mutatorName": "Arithmetic",
                      "replacement": "invalid",
                      "description": "compile error",
                      "status": "CompileError",
                      "location": { "start": { "line": 121, "column": 1 }, "end": { "line": 121, "column": 5 } }
                    },
                    {
                      "id": "6",
                      "mutatorName": "Comparison",
                      "replacement": "crash1",
                      "description": "runtime crash",
                      "status": "RuntimeError",
                      "location": { "start": { "line": 122, "column": 1 }, "end": { "line": 122, "column": 5 } }
                    },
                    {
                      "id": "7",
                      "mutatorName": "Comparison",
                      "replacement": "crash2",
                      "description": "worker crash",
                      "status": "Killed",
                      "statusReason": "worker process crashed with StackOverflowException",
                      "location": { "start": { "line": 123, "column": 1 }, "end": { "line": 123, "column": 5 } }
                    },
                    {
                      "id": "8",
                      "mutatorName": "Comparison",
                      "replacement": "loop",
                      "description": "timed out",
                      "status": "Timeout",
                      "location": { "start": { "line": 124, "column": 1 }, "end": { "line": 124, "column": 5 } }
                    },
                    {
                      "id": "9",
                      "mutatorName": "Comparison",
                      "replacement": "pending",
                      "description": "never checked",
                      "status": "Pending",
                      "location": { "start": { "line": 125, "column": 1 }, "end": { "line": 125, "column": 5 } }
                    }
                  ]
                }
              },
              "testFiles": {
                "tests/Aion.Test/TimeSeriesTest.cs": {
                  "tests": [
                    { "id": "a1", "name": "Aion.Test.TimeSeriesTest.Create_ShouldUsePerformanceByDefault" },
                    { "id": "a2", "name": "Aion.Test.TimeSeriesTest.AlignedTimestamps_ShouldRoundTrip(granularity: Hour)" }
                  ]
                }
              }
            }
            """;

        var parsed = MutatoReportParser.ParseJson(json, stageRoot: @"C:\repo\artifacts\stage");

        parsed.Killed.Should().Be(1);
        parsed.Survived.Should().Be(1);
        parsed.Uncovered.Should().Be(1);
        parsed.Ignored.Should().Be(1);
        parsed.Invalid.Should().Be(1);
        parsed.CrashOnly.Should().Be(2);
        parsed.Timeout.Should().Be(1);
        parsed.Unverified.Should().Be(1);

        parsed.SelectedSites.Should().ContainSingle()
            .Which.Should().Be("src/Aion/Internal/Storage/SlotWindow.cs:117-125 (9 mutants)");

        parsed.Survivors.Should().ContainSingle()
            .Which.Should().Contain("src/Aion/Internal/Storage/SlotWindow.cs:118")
            .And.Contain(">= -> >");

        parsed.UncoveredFindings.Should().ContainSingle()
            .Which.Should().Contain("src/Aion/Internal/Storage/SlotWindow.cs:119");

        parsed.TestIdentities.Should().Equal(
            "Aion.Test.TimeSeriesTest.Create_ShouldUsePerformanceByDefault",
            "Aion.Test.TimeSeriesTest.AlignedTimestamps_ShouldRoundTrip(granularity: Hour)");
    }

    [Fact]
    public void ParseJson_ShouldThrowFormatExceptionOnMalformedJson()
    {
        Action act = () => MutatoReportParser.ParseJson("{ not valid json", stageRoot: null);

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void ParseJson_ShouldThrowFormatExceptionWhenFilesPropertyIsMissing()
    {
        Action act = () => MutatoReportParser.ParseJson("""{ "schemaVersion": "1" }""", stageRoot: null);

        act.Should().Throw<FormatException>();
    }
}
