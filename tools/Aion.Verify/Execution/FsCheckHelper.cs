using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Aion.Verify.Execution;

public sealed record FsCheckFailureDetails(
    string? ReportedRunSeed,
    string? FailingStepSeed,
    int? TestsBeforeFailure,
    int? Shrinks,
    string? MinimizedCounterexample);

public static partial class FsCheckHelper
{
    public const int DefaultWeeklySampleCount = 500;
    public const int MinSampleCount = 1;
    public const int MaxSampleCount = 10_000;
    public const string StorageHistoryPropertyFilter = "FullyQualifiedName~StorageHistoryPropertyTest";

    private static readonly XNamespace _trxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    [GeneratedRegex(@"Falsifiable,\s+after\s+(?<tests>\d+)\s+tests?(?:\s+\((?<shrinks>\d+)\s+shrinks?\))?\s+\((?<seed>\d+)\s*,\s*(?<gamma>\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex FalsifiableHeaderRegex();

    [GeneratedRegex(@"Last\s+step\s+was\s+invoked\s+with\s+size\s+of\s+(?<size>\d+)\s+and\s+seed\s+of\s+\((?<seed>\d+)\s*,\s*(?<gamma>\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex LastStepSeedRegex();

    public static bool TryNormalizeSeed(string? raw, out string? normalized, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            error = "FsCheck seed must be '<seed>,<gamma>' or '<seed>,<gamma>,<size>'.";
            return false;
        }

        var trimmed = raw.Trim().Trim('(', ')');
        var parts = trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 ||
            !ulong.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed) ||
            !ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gamma))
        {
            normalized = null;
            error = $"Invalid FsCheck seed '{raw}'. Expected '<seed>,<gamma>' or '<seed>,<gamma>,<size>' with unsigned 64-bit integers.";
            return false;
        }

        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                normalized = null;
                error = $"Invalid FsCheck seed size in '{raw}'. Size must be a non-negative integer.";
                return false;
            }

            normalized = string.Create(CultureInfo.InvariantCulture, $"{seed},{gamma},{size}");
            error = null;
            return true;
        }

        normalized = string.Create(CultureInfo.InvariantCulture, $"{seed},{gamma}");
        error = null;
        return true;
    }

    public static string GenerateRandomSeed()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        var seed = BinaryPrimitives.ReadUInt64LittleEndian(bytes[..8]);
        var gamma = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]) | 1UL;
        return string.Create(CultureInfo.InvariantCulture, $"{seed},{gamma}");
    }

    public static FsCheckFailureDetails? ExtractFailureDetails(string? trxXml, string? stdOut, string? stdErr)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(trxXml))
        {
            var trxMessage = ExtractTrxFailureMessages(trxXml);
            if (!string.IsNullOrWhiteSpace(trxMessage))
                candidates.Add(trxMessage);
        }

        if (!string.IsNullOrWhiteSpace(stdOut))
            candidates.Add(stdOut);

        if (!string.IsNullOrWhiteSpace(stdErr))
            candidates.Add(stdErr);

        foreach (var text in candidates)
        {
            var header = FalsifiableHeaderRegex().Match(text);
            var step = LastStepSeedRegex().Match(text);
            var shrunk = ExtractBlock(text, "Shrunk:");
            var original = ExtractBlock(text, "Original:");
            var counterexample = shrunk ?? original;

            if (!header.Success && !step.Success && string.IsNullOrWhiteSpace(counterexample))
                continue;

            int? tests = header.Success
                ? int.Parse(header.Groups["tests"].Value, CultureInfo.InvariantCulture)
                : null;
            int? shrinks = header.Success && header.Groups["shrinks"].Success
                ? int.Parse(header.Groups["shrinks"].Value, CultureInfo.InvariantCulture)
                : null;
            string? runSeed = header.Success
                ? $"{header.Groups["seed"].Value},{header.Groups["gamma"].Value}"
                : null;
            string? stepSeed = step.Success
                ? $"{step.Groups["seed"].Value},{step.Groups["gamma"].Value},{step.Groups["size"].Value}"
                : null;

            return new FsCheckFailureDetails(
                ReportedRunSeed: runSeed,
                FailingStepSeed: stepSeed,
                TestsBeforeFailure: tests,
                Shrinks: shrinks,
                MinimizedCounterexample: counterexample);
        }

        return null;
    }

    public static IReadOnlyList<string> BuildReplayCommands(
        string rotationSlotName,
        int sampleCount,
        string runSeed,
        string? failingStepSeed)
    {
        var commands = new List<string>
        {
            $"AION_FSCHECK_MAX_TEST={sampleCount} AION_FSCHECK_REPLAY=\"{runSeed}\" dotnet test tests/Aion.Test/Aion.Test.csproj -c Release --filter \"{StorageHistoryPropertyFilter}\"",
            $"dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll weekly --rotation-slot {rotationSlotName} --fscheck-samples {sampleCount} --fscheck-seed \"{runSeed}\""
        };

        if (!string.IsNullOrWhiteSpace(failingStepSeed))
        {
            commands.Add(
                $"AION_FSCHECK_MAX_TEST={sampleCount} AION_FSCHECK_REPLAY=\"{failingStepSeed}\" dotnet test tests/Aion.Test/Aion.Test.csproj -c Release --filter \"{StorageHistoryPropertyFilter}\"");
        }

        return commands;
    }

    private static string? ExtractTrxFailureMessages(string trxXml)
    {
        try
        {
            var document = XDocument.Parse(trxXml);
            var root = document.Root;
            if (root is null)
                return null;

            var ns = root.Name.Namespace == XNamespace.None ? XNamespace.None : root.Name.Namespace;
            if (ns == XNamespace.None && root.Descendants(_trxNamespace + "UnitTestResult").Any())
                ns = _trxNamespace;

            var messages = root
                .Descendants(ns + "UnitTestResult")
                .Select(r => r.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")?.Value)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .ToArray();

            return messages.Length == 0 ? null : string.Join("\n\n", messages);
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractBlock(string text, string header)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (!trimmed.Equals(header, StringComparison.Ordinal))
                continue;

            var captured = new List<string>();
            for (var j = i + 1; j < lines.Length; j++)
            {
                var line = lines[j].Trim();
                if (line.Length == 0 ||
                    line.Equals("Shrunk:", StringComparison.Ordinal) ||
                    line.Equals("Original:", StringComparison.Ordinal) ||
                    line.StartsWith("with exception:", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                captured.Add(line);
            }

            if (captured.Count > 0)
                return string.Join(" ", captured);
        }

        return null;
    }
}
