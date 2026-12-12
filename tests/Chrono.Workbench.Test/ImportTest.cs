using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Npgsql;
using Xunit;
using static Chrono.Workbench.Test.ImportCsv;

namespace Chrono.Workbench.Test;

[Collection("Workbench")]
public class ImportTest(WorkbenchFixture fixture)
{
    private const string OneRow = "2024-01-01T00:00:00Z,1";
    private readonly string _name = $"Meter {Guid.NewGuid():N}";
    private readonly Guid _key = Guid.NewGuid();

    [Fact]
    public async Task MapsSparseRowsAndPublishesOnlyCanonicalPointsAndOrigin()
    {
        const string rows = """
            "private_note, ignored",2.5,2024-01-01T02:00:00Z
            private_note,0,2024-01-01T01:00:00+01:00
            """;
        using var request = Request(_name, rows, _key, header: "notes,private_value,private_timestamp");
        Receipt receipt = await SubmitAsync(fixture.Client, request);
        Attempt attempt = await WaitAsync(fixture.Client, receipt);
        attempt.Status.Should().Be("Succeeded");
        attempt.SeriesId.Should().NotBeNull();
        attempt.VersionId.Should().NotBeNull();

        await using var query = fixture.Database.CreateCommand("""
            SELECT s.kind, v.operation, v.revision_number, v.point_count, v.min_at, v.max_at, v.payload_hash,
                   ARRAY(SELECT value FROM time_series_point WHERE point_payload_id = p.id ORDER BY observed_at),
                   row_to_json(s)::text || row_to_json(v)::text || row_to_json(p)::text || row_to_json(a)::text
            FROM time_series s
            JOIN time_series_version v ON v.series_id = s.id AND v.id = s.current_version_id
            JOIN point_payload p ON p.id = v.point_payload_id
            JOIN publication_attempt a ON a.id = v.attempt_id AND a.id = p.attempt_id AND a.series_id = s.id
            WHERE s.id = $1 AND v.id = $2 AND a.id = $3 AND a.status = 'Succeeded'
            """);
        query.Parameters.AddWithValue(attempt.SeriesId!.Value);
        query.Parameters.AddWithValue(attempt.VersionId!.Value);
        query.Parameters.AddWithValue(receipt.AttemptId);
        await using var reader = await query.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetString(0).Should().Be("Source");
        reader.GetString(1).Should().Be("Initial");
        reader.GetInt32(2).Should().Be(1);
        reader.GetInt64(3).Should().Be(2);
        var midnight = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        reader.GetDateTime(4).Should().Be(midnight);
        reader.GetDateTime(5).Should().Be(midnight.AddHours(2));
        byte[] hash = reader.GetFieldValue<byte[]>(6);
        hash.Should().NotBeEmpty();
        reader.GetFieldValue<double[]>(7).Should().Equal(0, 2.5);
        reader.GetString(8).Should().NotContain("private_", "CSV column names, filename and notes are discarded");
        await reader.CloseAsync();

        var equivalent = await PublishAsync(fixture.Client, $"Other {_name}", """
            2024-01-01T00:00:00Z,0
            2024-01-01T02:00:00Z,2.50
            """);
        await using var other = fixture.Database.CreateCommand("SELECT payload_hash FROM time_series_version WHERE id = $1");
        other.Parameters.AddWithValue(equivalent.VersionId);
        ((byte[])(await other.ExecuteScalarAsync())!).Should().Equal(hash);
    }

    [Fact]
    public async Task AdjacentMicrosecondsSurviveOffsetNormalization()
    {
        var series = await PublishAsync(fixture.Client, _name, """
            2024-01-01T01:00:00.1234560+01:00,1
            2024-01-01T00:00:00.123457Z,2
            """, "NonStandard");
        await using var query = fixture.Database.CreateCommand("""
            SELECT array_agg(observed_at ORDER BY observed_at) FROM time_series_point p
            JOIN time_series_version v ON v.point_payload_id = p.point_payload_id WHERE v.id = $1
            """);
        query.Parameters.AddWithValue(series.VersionId);
        DateTime midnight = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ((DateTime[])(await query.ExecuteScalarAsync())!).Should()
            .Equal(midnight.AddMicroseconds(123456), midnight.AddMicroseconds(123457));
    }

    [Theory]
    [InlineData("UPDATE time_series_version SET point_count = 2 WHERE id = $1")]
    [InlineData("DELETE FROM time_series_version WHERE id = $1")]
    [InlineData("""
        INSERT INTO time_series_point (point_payload_id, observed_at, value)
        SELECT point_payload_id, max_at + interval '1 hour', 2 FROM time_series_version WHERE id = $1
        """)]
    [InlineData("UPDATE time_series_point SET value = 2 WHERE point_payload_id = (SELECT point_payload_id FROM time_series_version WHERE id = $1)")]
    [InlineData("DELETE FROM time_series_point WHERE point_payload_id = (SELECT point_payload_id FROM time_series_version WHERE id = $1)")]
    public async Task DatabaseRejectsMutationsOfPublishedData(string sql)
    {
        var series = await PublishAsync(fixture.Client, _name, OneRow);
        await using var mutation = fixture.Database.CreateCommand(sql);
        mutation.Parameters.AddWithValue(series.VersionId);
        Func<Task> execute = () => mutation.ExecuteNonQueryAsync();
        await execute.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == PostgresErrorCodes.RaiseException);
    }

    [Theory]
    [InlineData("", "at least one")]
    [InlineData("private_bad_time,1", "timestamp")]
    [InlineData("2024-01-01T00:00:00Z,1,private_extra_field", "columns")]
    [InlineData("2024-01-01T00:00:00,1", "timestamp")]
    [InlineData("2024-01-01T00:00:00.1234561Z,1", "microsecond", "NonStandard")]
    [InlineData("2024-01-01T00:00:00.12345601Z,1", "microsecond", "NonStandard")]
    [InlineData("2024-01-01T00:15:00Z,1", "align")]
    [InlineData("2024-01-01T00:00:00+00:30,1", "align")]
    [InlineData(OneRow + "\n2024-01-01T01:00:00+01:00,2", "duplicate")]
    [InlineData("2024-01-01T00:00:00Z,NaN", "finite")]
    [InlineData("2024-01-01T00:00:00Z,-Infinity", "finite")]
    [InlineData("2024-01-01T00:00:00Z,1e999", "finite")]
    [InlineData("2024-01-01T00:00:00Z,", "finite")]
    public async Task InvalidCsvRetainsADiagnosticAndPublishesNothing(string rows, string reason, string period = "Hour")
    {
        using var request = Request(_name, rows, _key, period);
        Receipt receipt = await SubmitAsync(fixture.Client, request);
        Attempt failed = await WaitAsync(fixture.Client, receipt);
        failed.Status.Should().Be("Failed");
        failed.Detail.Should().ContainEquivalentOf(reason);
        failed.Detail.Should().NotContain("private_");
        await AssertNoPublicationAsync(failed);
    }

    [Fact]
    public async Task RejectsIncompatiblePeriodAndAlignment()
    {
        using var request = Request(_name, OneRow, _key, "Day", alignment: "Unrestricted");
        using var response = await fixture.Client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().ContainEquivalentOf("alignment");
        (await FindSeriesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ConcurrentRetriesAndReopeningReturnTheOriginalPublication()
    {
        using var first = Request(_name, OneRow, _key);
        using var retry = Request(_name, OneRow, _key);
        Receipt[] receipts = await Task.WhenAll(SubmitAsync(fixture.Client, first), SubmitAsync(fixture.Client, retry));
        receipts[0].Should().Be(receipts[1]);
        Attempt original = await WaitAsync(fixture.Client, receipts[0]);
        original.Status.Should().Be("Succeeded");

        await fixture.RestartAsync();

        using var replay = Request(_name, OneRow, _key);
        Receipt receipt = await SubmitAsync(fixture.Client, replay);
        (await WaitAsync(fixture.Client, receipt)).Should().Be(original);
        using var conflict = Request(_name, OneRow, Guid.NewGuid());
        using var response = await fixture.Client.SendAsync(conflict);
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);

        JsonElement item = (await FindSeriesAsync()).Should().ContainSingle().Which;
        item.GetProperty("id").GetGuid().Should().Be(original.SeriesId!.Value);
        item.GetProperty("currentVersionId").GetGuid().Should().Be(original.VersionId!.Value);
        item.GetProperty("unit").GetString().Should().Be("kW");
        item.GetProperty("period").GetString().Should().Be("Hour");
        item.GetProperty("alignment").GetString().Should().Be("UTC");
        await using var count = fixture.Database.CreateCommand("SELECT count(*) FROM time_series_version WHERE series_id = $1");
        count.Parameters.AddWithValue(original.SeriesId);
        (await count.ExecuteScalarAsync()).Should().Be(1L);
    }

    [Fact]
    public async Task CommittedBatchesStayPrivateUntilTheCompleteVersionIsPublished()
    {
        const int pointCount = 9000;
        using var request = Request(_name, HourlyRows(pointCount), _key);
        await using var connection = await fixture.Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // Allow reads and COPY but pause the publisher at the version insert.
        await using var gate = new NpgsqlCommand("LOCK TABLE time_series_version IN SHARE MODE", connection, transaction);
        await gate.ExecuteNonQueryAsync();
        Receipt receipt = await SubmitAsync(fixture.Client, request);
        var running = await fixture.Client.GetFromJsonAsync<Attempt>(receipt.StatusUrl);
        running!.Status.Should().Be("Running");
        running.VersionId.Should().BeNull();
        (await FindSeriesAsync()).Should().BeEmpty();

        // PostgreSQL xmin identifies the transaction that inserted each point.
        await using var staged = fixture.Database.CreateCommand("""
            SELECT count(*), count(DISTINCT p.xmin::text), count(v.id)
            FROM time_series_point p JOIN point_payload b ON b.id = p.point_payload_id
            LEFT JOIN time_series_version v ON v.point_payload_id = b.id
            WHERE b.attempt_id = $1
            """);
        staged.Parameters.AddWithValue(receipt.AttemptId);
        await using (var reader = await staged.ExecuteReaderAsync())
        {
            (await reader.ReadAsync()).Should().BeTrue();
            reader.GetInt64(0).Should().Be(pointCount);
            reader.GetInt64(1).Should().BeGreaterThan(1, "batches commit in separate transactions");
            reader.GetInt64(2).Should().Be(0);
        }

        await transaction.CommitAsync();
        Attempt completed = await WaitAsync(fixture.Client, receipt);
        completed.Status.Should().Be("Succeeded");
        JsonElement item = (await FindSeriesAsync()).Should().ContainSingle().Which;
        item.GetProperty("currentVersionId").GetGuid().Should().Be(completed.VersionId!.Value);
        await using var count = fixture.Database.CreateCommand("""
            SELECT count(*) FROM time_series_version v JOIN time_series_point p USING (point_payload_id)
            WHERE v.id = $1 AND v.point_count = $2
            """);
        count.Parameters.AddWithValue(completed.VersionId);
        count.Parameters.AddWithValue(pointCount);
        (await count.ExecuteScalarAsync()).Should().Be((long)pointCount);
    }

    [Fact]
    public async Task FailureRecordingSuccessRollsBackVersionAndCurrentPointer()
    {
        // Force only this attempt's final status change to fail after inserting the version.
        await using var inject = fixture.Database.CreateCommand($"""
            ALTER TABLE publication_attempt ADD CONSTRAINT test_reject_success
            CHECK (idempotency_key <> '{_key}' OR status <> 'Succeeded') NOT VALID
            """);
        await inject.ExecuteNonQueryAsync();
        try
        {
            using var request = Request(_name, OneRow, _key);
            Receipt receipt = await SubmitAsync(fixture.Client, request);
            Attempt failed = await WaitAsync(fixture.Client, receipt);
            failed.Status.Should().Be("Failed");
            failed.Detail.Should().ContainEquivalentOf("publish");
            await AssertNoPublicationAsync(failed);
        }
        finally
        {
            await using var cleanup = fixture.Database.CreateCommand(
                "ALTER TABLE publication_attempt DROP CONSTRAINT test_reject_success");
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task DuplicateAcrossBatchesDiscardsEvenPreviouslyCommittedPoints()
    {
        using var request = Request(_name, HourlyRows(5000) + "\n1970-01-01T00:00:00Z,0", _key);
        Receipt receipt = await SubmitAsync(fixture.Client, request);
        Attempt failed = await WaitAsync(fixture.Client, receipt);
        failed.Status.Should().Be("Failed");
        failed.Detail.Should().Contain("Row 5002").And.ContainEquivalentOf("duplicate");
        await AssertNoPublicationAsync(failed);
        await PublishAsync(fixture.Client, _name, OneRow);
    }

    [Fact]
    public async Task TruncatedMultipartBodyFailsAfterStagingAndCleansUp()
    {
        using var request = Request(_name, HourlyRows(5000), _key);
        using var multipart = request.Content!;
        byte[] body = await multipart.ReadAsByteArrayAsync();
        // Cut the final CSV records and closing boundary off the wire.
        request.Content = new ByteArrayContent(body, 0, body.Length - 256);
        request.Content.Headers.ContentType = multipart.Headers.ContentType;

        Receipt receipt = await SubmitAsync(fixture.Client, request);
        Attempt failed = await WaitAsync(fixture.Client, receipt);
        failed.Status.Should().Be("Failed");
        failed.Detail.Should().ContainEquivalentOf("interrupted");
        await AssertNoPublicationAsync(failed);
    }

    [Fact]
    public async Task RestartDiscardsAnInterruptedUploadAndReleasesItsName()
    {
        // Simulate process loss after a committed COPY but before the end of the stream.
        Guid attemptId = Guid.NewGuid();
        await using var seed = fixture.Database.CreateCommand("""
            WITH attempt AS (
                INSERT INTO publication_attempt (id, idempotency_key, status) VALUES ($1, $2, 'Running') RETURNING id
            ), reservation AS (
                INSERT INTO source_import (attempt_id, display_name, unit, period, alignment)
                SELECT id, $3, 'kW', 'Hour', 'UTC' FROM attempt
            ), payload AS (
                INSERT INTO point_payload (id, attempt_id) SELECT gen_random_uuid(), id FROM attempt RETURNING id
            )
            INSERT INTO time_series_point SELECT id, '2024-01-01T00:00:00Z', 1 FROM payload
            """);
        seed.Parameters.AddWithValue(attemptId);
        seed.Parameters.AddWithValue(_key);
        seed.Parameters.AddWithValue(_name);
        await seed.ExecuteNonQueryAsync();

        await fixture.RestartAsync();

        Attempt failed = await WaitAsync(fixture.Client, new Receipt(attemptId, $"/api/v1/attempts/{attemptId}"));
        failed.Status.Should().Be("Failed");
        failed.Detail.Should().ContainEquivalentOf("interrupted");
        await AssertNoPublicationAsync(failed);
        await PublishAsync(fixture.Client, _name, OneRow);
    }

    private static string HourlyRows(int count) => string.Join('\n', Enumerable.Range(0, count)
        .Select(index => $"{DateTime.UnixEpoch.AddHours(index):O},{index}"));

    private async Task<JsonElement[]> FindSeriesAsync()
    {
        var page = await fixture.Client.GetFromJsonAsync<JsonElement>($"/api/v1/series?search={Uri.EscapeDataString(_name)}");
        return page.GetProperty("items").EnumerateArray().ToArray();
    }

    private async Task AssertNoPublicationAsync(Attempt failed)
    {
        failed.SeriesId.Should().BeNull();
        failed.VersionId.Should().BeNull();
        (await FindSeriesAsync()).Should().BeEmpty();
        await using var query = fixture.Database.CreateCommand("""
            SELECT EXISTS (SELECT FROM time_series_version WHERE attempt_id = $1)
                OR EXISTS (SELECT FROM point_payload WHERE attempt_id = $1)
                OR EXISTS (SELECT FROM source_import WHERE attempt_id = $1)
            """);
        query.Parameters.AddWithValue(failed.AttemptId);
        (await query.ExecuteScalarAsync()).Should().Be(false);
    }
}
