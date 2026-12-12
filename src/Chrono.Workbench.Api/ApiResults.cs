namespace Chrono.Workbench.Api;

internal static class ApiResults
{
    public static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });
}
