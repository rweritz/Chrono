using Chrono.TimeSeries;
using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace Chrono.Workbench.Api;

public static class ImportEndpoints
{
    public static void MapImports(this RouteGroupBuilder group)
    {
        group.MapPost("/series/imports", UploadAsync);
        group.MapGet("/attempts/{id:guid}", async (Guid id, NpgsqlDataSource database, CancellationToken token) =>
            await new SourceImports(database).GetAsync(id, token) is { } attempt
                ? Results.Ok(attempt)
                : Problem(404, "attempt_not_found", "The requested import attempt does not exist."));
    }

    private static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });

    private static async Task<IResult> UploadAsync(HttpRequest request, NpgsqlDataSource database,
        ILoggerFactory logs, CancellationToken token)
    {
        if (!Guid.TryParse(request.Headers["Idempotency-Key"], out var key) || key == Guid.Empty)
            return Problem(400, "invalid_idempotency_key", "Supply a UUID in the Idempotency-Key header.");
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 and <= 128 } boundary)
            return Problem(400, "invalid_multipart", "Supply a multipart/form-data request with a boundary.");

        // MultipartReader consumes the file directly. Avoid form binding, which
        // buffers the upload on disk and applies a whole-file limit.
        var limit = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
            limit.MaxRequestBodySize = null;
        var multipart = new MultipartReader(boundary, request.Body);
        Upload upload;
        try
        {
            upload = await ReadUploadAsync(multipart, token);
        }
        catch (ImportValidationException ex)
        {
            return Problem(422, "invalid_import", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return Problem(400, "invalid_multipart", "The multipart request is incomplete or malformed.");
        }

        var imports = new SourceImports(database);
        var reservation = await imports.ReserveAsync(key, upload.Name, upload.Unit,
            upload.Period.ToString(), upload.Alignment, token);
        if (reservation is null)
            return Problem(409, "name_conflict", "This series name is already in use. Choose another name.");

        Guid attemptId = reservation.AttemptId;
        if (reservation.NewPayloadId is Guid payloadId)
        {
            try
            {
                long count = await CsvPointLoader.LoadAsync(database, payloadId, upload.File,
                    upload.Period, upload.TimestampColumn, upload.ValueColumn, token);
                if (await multipart.ReadNextSectionAsync(token) is not null)
                    throw new ImportValidationException("Supply exactly one CSV file as the last form part.");
                await imports.FinishUploadAsync(attemptId, count, token);
            }
            catch (ImportValidationException ex)
            {
                await imports.FailAsync(attemptId, ex.Message);
            }
            catch (Exception ex)
            {
                logs.CreateLogger(nameof(ImportEndpoints)).LogWarning("Upload {AttemptId} failed ({Reason})",
                    attemptId, ex.GetType().Name);
                await imports.FailAsync(attemptId, "The upload was interrupted. Import the file again.");
            }
        }

        string statusUrl = $"/api/v1/attempts/{attemptId}";
        return Results.Accepted(statusUrl, new { attemptId, statusUrl });
    }

    private sealed record Upload(string Name, string Unit, Period Period, string Alignment,
        string TimestampColumn, string ValueColumn, Stream File);

    private static async Task<Upload> ReadUploadAsync(MultipartReader reader, CancellationToken token)
    {
        var fields = new Dictionary<string, string>();
        string Required(string name, int maxLength)
        {
            if (!fields.TryGetValue(name, out string? value) || string.IsNullOrWhiteSpace(value)
                || value.Length > maxLength || value.Contains('\0'))
                throw new ImportValidationException($"Supply {name} with 1 to {maxLength} characters.");
            return value;
        }

        while (await reader.ReadNextSectionAsync(token) is { } section)
        {
            var disposition = section.GetContentDispositionHeader();
            string? name = HeaderUtilities.RemoveQuotes(disposition?.Name ?? default).Value;
            if (name == "file" && disposition?.IsFileDisposition() == true)
            {
                string periodName = Required("period", 32);
                if (!Enum.TryParse<Period>(periodName, out var period) || Enum.GetName(period) != periodName)
                    throw new ImportValidationException("Select a recognized Chrono period.");
                string alignment = period == Period.NonStandard ? "Unrestricted" : "UTC";
                if (Required("alignment", 16) != alignment)
                    throw new ImportValidationException($"Select {alignment} alignment for {period}.");
                string timestamp = Required("timestampColumn", 256);
                string value = Required("valueColumn", 256);
                if (timestamp == value)
                    throw new ImportValidationException("Select distinct timestamp and value columns.");
                return new Upload(Required("displayName", 200).Trim(), Required("unit", 64).Trim(),
                    period, alignment, timestamp, value, section.Body);
            }

            if (name is null || disposition?.IsFormDisposition() != true || fields.Count >= 6)
                throw new ImportValidationException("Supply the six import fields followed by one file.");
            using var text = new StreamReader(section.Body, leaveOpen: true);
            var buffer = new char[257];
            int length = await text.ReadBlockAsync(buffer, token);
            if (length == buffer.Length || !fields.TryAdd(name, new string(buffer, 0, length)))
                throw new ImportValidationException("Supply each field once, with at most 256 characters.");
        }
        throw new ImportValidationException("Supply a CSV file as the last form part.");
    }
}
