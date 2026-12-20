namespace Chrono.Workbench.Api;

internal static class ApiResults
{
    public static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult InvalidLimit() => Problem(400, "invalid_limit", "Use a positive integer for limit.");

    public static IResult MissingSheet() => Problem(404, "sheet_not_found", "This sheet does not exist.");

    public static IResult MissingSeries() => Problem(404, "series_not_found", "This series does not exist.");

    public static IResult MissingVersion() => Problem(404, "version_not_found", "This series has no such published version.");
}
