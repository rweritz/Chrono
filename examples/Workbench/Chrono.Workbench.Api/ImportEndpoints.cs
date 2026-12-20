using Chrono.TimeSeries;
using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class ImportEndpoints
{
    public static void MapImports(this RouteGroupBuilder group)
    {
        group.MapPost("/series/imports", (HttpRequest request, NpgsqlDataSource database,
            ILoggerFactory logs, CancellationToken token) => UploadAsync(null, request, database, logs, token));
        group.MapPost("/series/{id:guid}/source-versions", (Guid id, HttpRequest request,
            NpgsqlDataSource database, ILoggerFactory logs, CancellationToken token) =>
            UploadAsync(id, request, database, logs, token));
        group.MapGet("/attempts/{id:guid}", async (Guid id, NpgsqlDataSource database, CancellationToken token) =>
            await new SourceImports(database).GetAsync(id, token) is { } attempt
                ? Results.Ok(attempt)
                : Problem(404, "attempt_not_found", "The requested import attempt does not exist."));
    }

    private static async Task<IResult> UploadAsync(Guid? seriesId, HttpRequest request, NpgsqlDataSource database,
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
            upload = await ReadUploadAsync(seriesId, multipart, token);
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
        ImportReservation? reservation;
        try
        {
            reservation = upload.Update is { } update
                ? await imports.ReserveUpdateAsync(key, update, token)
                : await imports.ReserveAsync(key, upload.Source!, token);
        }
        catch (SourceConflictException ex)
        {
            return ex.Reason switch
            {
                SourceConflict.Missing => MissingSeries(),
                SourceConflict.Derived => Problem(422, "not_source", "Only source series can receive source updates."),
                SourceConflict.Archived => Problem(409, "archived_series", "Archived series cannot be updated."),
                SourceConflict.Stale => Problem(409, "stale_base", "The source has changed. Refresh before editing."),
                SourceConflict.InvalidRestore => Problem(422, "invalid_restore", "Select a version of this source to restore."),
                _ => Problem(409, "key_conflict", "This idempotency key belongs to another operation.")
            };
        }
        if (reservation is null)
            return Problem(409, "name_conflict", "This series name is already in use. Choose another name.");

        Guid attemptId = reservation.AttemptId;
        if (reservation.NewPayloadId is Guid payloadId)
        {
            try
            {
                long count = 0;
                if (upload.Csv is { } csv)
                {
                    count = await CsvPointLoader.LoadAsync(database, payloadId, csv.File,
                        reservation.Period, csv.TimestampColumn, csv.ValueColumn, token,
                        upload.Update?.Operation == "Correction", reservation.AppendAfter);
                    if (await multipart.ReadNextSectionAsync(token) is not null)
                        throw new ImportValidationException("Supply exactly one CSV file as the last form part.");
                }
                if (upload.Update is { } edit)
                    count = await imports.CompletePayloadAsync(payloadId, edit, count, token);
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

    private sealed record CsvFile(string TimestampColumn, string ValueColumn, Stream File);
    private sealed record Upload(SourceDescription? Source, SourceUpdate? Update, CsvFile? Csv);

    private static async Task<Upload> ReadUploadAsync(Guid? seriesId, MultipartReader reader, CancellationToken token)
    {
        var fields = new Dictionary<string, string>();
        string Required(string name, int maxLength)
        {
            if (!fields.TryGetValue(name, out string? value) || string.IsNullOrWhiteSpace(value)
                || value.Length > maxLength || value.Contains('\0'))
                throw new ImportValidationException($"Supply {name} with 1 to {maxLength} characters.");
            return value;
        }

        Guid Version(string name) =>
            Guid.TryParse(Required(name, 36), out Guid version) && version != Guid.Empty
                ? version : throw new ImportValidationException($"Supply a valid {name}.");

        Stream? file = null;
        while (await reader.ReadNextSectionAsync(token) is { } section)
        {
            var disposition = section.GetContentDispositionHeader();
            string? name = HeaderUtilities.RemoveQuotes(disposition?.Name ?? default).Value;
            if (name == "file" && disposition?.IsFileDisposition() == true)
            {
                file = section.Body;
                break;
            }

            if (name is null || disposition?.IsFormDisposition() != true || fields.Count >= 6)
                throw new ImportValidationException("Supply the expected form fields before any file.");
            using var text = new StreamReader(section.Body, leaveOpen: true);
            var buffer = new char[257];
            int length = await text.ReadBlockAsync(buffer, token);
            if (length == buffer.Length || !fields.TryAdd(name, new string(buffer, 0, length)))
                throw new ImportValidationException("Supply each field once, with at most 256 characters.");
        }

        SourceDescription? source = null;
        SourceUpdate? update = null;
        if (seriesId is Guid id)
        {
            string operation = Required("operation", 16);
            Guid baseVersion = Version("baseVersionId");
            if (operation == "Restore")
            {
                Guid restored = Version("restoredFromVersionId");
                if (file is not null || fields.Count != 3)
                    throw new ImportValidationException("Restore needs only the operation, base and restored version IDs.");
                return new Upload(null, new SourceUpdate(id, operation, baseVersion, restored), null);
            }
            if (operation is not ("Append" or "Correction" or "Replacement") || fields.Count != 4)
                throw new ImportValidationException("Supply Append, Correction or Replacement, the base version and CSV mapping.");
            update = new SourceUpdate(id, operation, baseVersion, null);
        }
        else
        {
            string periodName = Required("period", 32);
            if (!Enum.TryParse<Period>(periodName, out var period) || Enum.GetName(period) != periodName)
                throw new ImportValidationException("Select a recognized Chrono period.");
            source = new SourceDescription(Required("displayName", 200).Trim(), Required("unit", 64).Trim(), period);
            if (Required("alignment", 16) != source.Alignment)
                throw new ImportValidationException($"Select {source.Alignment} alignment for {period}.");
        }
        if (file is null)
            throw new ImportValidationException("Supply a CSV file as the last form part.");
        string timestamp = Required("timestampColumn", 256);
        string value = Required("valueColumn", 256);
        if (timestamp == value)
            throw new ImportValidationException("Select distinct timestamp and value columns.");
        return new Upload(source, update, new CsvFile(timestamp, value, file));
    }
}
