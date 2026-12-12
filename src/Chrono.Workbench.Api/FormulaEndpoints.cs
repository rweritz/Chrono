using Chrono.Workbench.Persistence;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class FormulaEndpoints
{
    public static void MapFormulas(this RouteGroupBuilder group)
    {
        group.MapPost("/formula-previews", PreviewAsync);
        group.MapPost("/series/derived", CreateAsync);
        group.MapGet("/series/{id:guid}/definition", GetAsync);
        group.MapPut("/series/{id:guid}/definition", UpdateAsync);
        group.MapGet("/series/{id:guid}/versions/{versionId:guid}", GetOriginAsync);
    }

    private sealed record DraftRequest(string? Expression, string? Unit, string? MissingValuePolicy,
        string? Period, string? Alignment, string? DisplayName, string? FormulaName,
        Guid? SeriesId, string? From, string? To)
    {
        public FormulaDraft Draft => new(Expression ?? "", Unit, MissingValuePolicy ?? "Intersection", Period, Alignment);
    }

    private static async Task<IResult> PreviewAsync(DraftRequest request, NpgsqlDataSource database, CancellationToken token)
    {
        if (!WorkbenchTimestamp.TryParse(request.From, out var from)
            || !WorkbenchTimestamp.TryParse(request.To, out var to) || from >= to)
            return Problem(400, "invalid_window",
                "Supply a start before the end, using ISO 8601 instants with explicit offsets and microsecond precision.");

        var preview = await new FormulaDefinitions(database).PreviewAsync(
            request.Draft, request.SeriesId, from.UtcDateTime, to.UtcDateTime, token);
        return preview is null ? MissingDefinition() : Results.Ok(preview);
    }

    private static async Task<IResult> GetAsync(Guid id, HttpResponse response,
        NpgsqlDataSource database, CancellationToken token)
    {
        var definition = await FormulaHistory.GetDefinitionAsync(database, id, token);
        if (definition is null)
            return MissingDefinition();

        response.Headers.ETag = ETag(definition.DesiredFormulaRevisionId);
        return Results.Ok(definition);
    }

    private static async Task<IResult> GetOriginAsync(Guid id, Guid versionId,
        NpgsqlDataSource database, CancellationToken token)
    {
        var origin = await FormulaHistory.GetOriginAsync(database, id, versionId, token);
        return origin is null
            ? Problem(404, "version_not_found", "This series has no such published version.")
            : Results.Ok(origin);
    }

    private static async Task<IResult> CreateAsync(DraftRequest request, HttpContext context,
        NpgsqlDataSource database, CancellationToken token)
    {
        if (!Guid.TryParse(context.Request.Headers["Idempotency-Key"], out var key) || key == Guid.Empty)
            return Problem(400, "invalid_idempotency_key", "Supply a UUID in the Idempotency-Key header.");

        string displayName = request.DisplayName?.Trim() ?? "";
        if (displayName.Length is 0 or > 200 || displayName.Contains('\0'))
            return Problem(422, "invalid_display_name", "Supply a display name of 1 to 200 characters.");

        string name = request.FormulaName ?? "";
        if (name.Length is 0 or > 200 || !char.IsAsciiLetterLower(name[0])
            || name.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '_'))
            return Problem(422, "invalid_formula_name",
                "Use 1 to 200 lowercase letters, digits or underscores, starting with a letter.");

        var identity = new DerivedIdentity(displayName, name, key);
        return await SaveAsync(new FormulaDefinitions(database).CreateAsync(identity, request.Draft, token), context.Response);
    }

    private static async Task<IResult> UpdateAsync(Guid id, DraftRequest request, HttpContext context,
        NpgsqlDataSource database, CancellationToken token)
    {
        string match = context.Request.Headers.IfMatch.ToString();
        if (match.Length == 0)
            return Problem(428, "missing_if_match", "Include the saved definition's ETag in If-Match.");
        if (match.Length != 34 || !Guid.TryParseExact(match.AsSpan(1, 32), "N", out var revision) || match != ETag(revision))
            return StaleDefinition();

        return await SaveAsync(new FormulaDefinitions(database).UpdateAsync(id, revision, request.Draft, token), context.Response);
    }

    private static async Task<IResult> SaveAsync(Task<FormulaSave> save, HttpResponse response)
    {
        FormulaSave result;
        try
        {
            result = await save;
        }
        catch (FormulaException error)
        {
            return Results.Problem(statusCode: 422, detail: error.Diagnostic.Message,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "invalid_formula",
                    ["diagnostics"] = new[] { error.Diagnostic }
                });
        }

        switch (result.Outcome)
        {
            case FormulaSaveOutcome.Missing:
                return MissingDefinition();
            case FormulaSaveOutcome.Stale:
                return StaleDefinition();
            case FormulaSaveOutcome.NameConflict:
                return Problem(409, "name_conflict", "This display name or formula name is already in use.");
            case FormulaSaveOutcome.KeyConflict:
                return Problem(409, "idempotency_conflict", "This key was used for a different derived series request.");
        }

        string statusUrl = $"/api/v1/series/{result.SeriesId}/status";
        response.Headers.ETag = ETag(result.DesiredFormulaRevisionId);
        var body = new
        {
            result.SeriesId, result.DesiredFormulaRevisionId, result.CurrentVersionId,
            result.Freshness, statusUrl, outcome = result.Outcome.ToString()
        };
        return result.Outcome == FormulaSaveOutcome.NoChange ? Results.Ok(body) : Results.Accepted(statusUrl, body);
    }

    private static string ETag(Guid revision) => $"\"{revision:N}\"";

    private static IResult MissingDefinition() => Problem(404, "definition_not_found", "This series has no definition.");

    private static IResult StaleDefinition() =>
        Problem(412, "stale_definition", "This definition has changed. Reload it before saving.");
}
