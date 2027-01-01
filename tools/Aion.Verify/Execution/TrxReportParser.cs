using System.Xml.Linq;
using Aion.Verify.Models;

namespace Aion.Verify.Execution;

public sealed record TrxFailedTest(
    string TestName,
    string? Message)
{
    public string DisplayText => string.IsNullOrEmpty(Message) ? TestName : $"{TestName}: {Message}";
}

public sealed record TrxParseResult(
    TestCounts Counts,
    IReadOnlyList<string> FailedTests,
    string? SummaryOutcome,
    IReadOnlyList<TrxFailedTest>? FailedTestEntries = null,
    IReadOnlyList<string>? TestNames = null);

public sealed record TrxDiscoverySummary(
    int TotalDiscovered,
    IReadOnlyDictionary<string, int> MethodMultiplicities);

public static class TrxReportParser
{
    private static readonly XNamespace _trxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static TrxParseResult ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return ParseXml(File.ReadAllText(path));
    }

    public static TrxDiscoverySummary ParseDiscoveryFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return ParseDiscoveryXml(File.ReadAllText(path));
    }

    public static TrxDiscoverySummary ParseDiscoveryXml(string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);

        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (Exception ex)
        {
            throw new FormatException($"Unable to parse TRX XML: {ex.Message}", ex);
        }

        var root = document.Root ?? throw new FormatException("TRX document has no root element.");
        var ns = root.Name.Namespace == XNamespace.None ? XNamespace.None : root.Name.Namespace;
        if (ns == XNamespace.None && root.Descendants(_trxNamespace + "Counters").Any())
            ns = _trxNamespace;

        var counters = root.Element(ns + "ResultSummary")?.Element(ns + "Counters")
            ?? throw new FormatException("TRX document is missing ResultSummary/Counters.");
        var total = ReadInt(counters, "total");

        var multiplicities = new Dictionary<string, int>(StringComparer.Ordinal);
        var resultsElement = root.Element(ns + "Results");
        if (resultsElement is not null)
        {
            foreach (var result in resultsElement.Elements(ns + "UnitTestResult"))
            {
                var rawName = result.Attribute("testName")?.Value;
                if (string.IsNullOrWhiteSpace(rawName))
                    continue;

                var methodName = NormalizeMethodName(rawName);
                multiplicities[methodName] = multiplicities.GetValueOrDefault(methodName) + 1;
            }
        }

        return new TrxDiscoverySummary(total, multiplicities);
    }

    public static string NormalizeMethodName(string rawTestName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawTestName);
        var trimmed = rawTestName.Trim();
        var parenIndex = trimmed.IndexOf('(');
        return parenIndex >= 0 ? trimmed[..parenIndex].TrimEnd() : trimmed;
    }

    public static TrxParseResult ParseXml(string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);

        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (Exception ex)
        {
            throw new FormatException($"Unable to parse TRX XML: {ex.Message}", ex);
        }

        var root = document.Root ?? throw new FormatException("TRX document has no root element.");
        var ns = root.Name.Namespace == XNamespace.None ? XNamespace.None : root.Name.Namespace;
        if (ns == XNamespace.None && root.Descendants(_trxNamespace + "Counters").Any())
            ns = _trxNamespace;

        var summary = root.Element(ns + "ResultSummary");
        var counters = summary?.Element(ns + "Counters")
            ?? throw new FormatException("TRX document is missing ResultSummary/Counters.");

        var total = ReadInt(counters, "total");
        var executed = counters.Attribute("executed") is not null ? ReadInt(counters, "executed") : (int?)null;
        var passed = ReadInt(counters, "passed");
        var failed = ReadInt(counters, "failed")
            + ReadInt(counters, "error")
            + ReadInt(counters, "timeout")
            + ReadInt(counters, "aborted");
        var notExecutedAttr = ReadInt(counters, "notExecuted");

        var failedTests = new List<string>();
        var failedTestEntries = new List<TrxFailedTest>();
        var testNames = new List<string>();
        var skippedUnitResults = 0;
        var resultsElement = root.Element(ns + "Results");
        if (resultsElement is not null)
        {
            foreach (var result in resultsElement.Elements(ns + "UnitTestResult"))
            {
                var testName = result.Attribute("testName")?.Value;
                if (!string.IsNullOrWhiteSpace(testName))
                    testNames.Add(testName);

                var outcome = result.Attribute("outcome")?.Value;
                if (IsSkippedOutcome(outcome))
                {
                    skippedUnitResults++;
                    continue;
                }

                if (!IsFailureOutcome(outcome))
                    continue;

                var effectiveName = testName ?? "(unnamed test)";
                var message = result
                    .Element(ns + "Output")
                    ?.Element(ns + "ErrorInfo")
                    ?.Element(ns + "Message")
                    ?.Value;

                string? firstLine = null;
                if (!string.IsNullOrWhiteSpace(message))
                {
                    firstLine = message
                        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault()
                        ?.Trim();
                }

                var entry = new TrxFailedTest(effectiveName, string.IsNullOrEmpty(firstLine) ? null : firstLine);
                failedTestEntries.Add(entry);
                failedTests.Add(entry.DisplayText);
            }
        }

        // VSTest/xUnit reports skipped facts with total > executed while leaving counters/@notExecuted as 0.
        var unexecutedCount = executed.HasValue ? Math.Max(0, total - executed.Value) : 0;
        var skipped = Math.Max(notExecutedAttr, Math.Max(unexecutedCount, skippedUnitResults));

        return new TrxParseResult(
            new TestCounts(Discovered: total, Passed: passed, Failed: failed, Skipped: skipped),
            failedTests,
            summary?.Attribute("outcome")?.Value,
            failedTestEntries,
            testNames);
    }

    private static int ReadInt(XElement element, string attributeName)
    {
        var value = element.Attribute(attributeName)?.Value;
        return int.TryParse(value, out var parsed) ? parsed : 0;
    }

    private static bool IsSkippedOutcome(string? outcome) =>
        outcome is not null && (
            outcome.Equals("NotExecuted", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("Skipped", StringComparison.OrdinalIgnoreCase));

    private static bool IsFailureOutcome(string? outcome) =>
        outcome is not null && (
            outcome.Equals("Failed", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("Aborted", StringComparison.OrdinalIgnoreCase));
}
