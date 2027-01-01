namespace Aion.Verify.Models;

public sealed record CommandRecord(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    int ExitCode,
    TimeSpan Elapsed)
{
    public string CommandLine => Arguments.Count == 0
        ? FileName
        : $"{FileName} {string.Join(' ', Arguments.Select(FormatArgument))}";

    private static string FormatArgument(string arg)
    {
        if (string.IsNullOrEmpty(arg))
            return "\"\"";

        return arg.Any(char.IsWhiteSpace) || arg.Contains('"')
            ? $"\"{arg.Replace("\"", "\\\"")}\""
            : arg;
    }
}
