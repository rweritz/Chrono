using Aion.Formulas;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Point = Aion.TimeSeriesPoint<double>;

namespace Aion.EntityFrameworkCore.PostgreSQL.Test;

public sealed class SeriesDataSourceTest(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task MixedLayoutsKeepTimestampGroupsTogetherAcrossPages()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var chunkId = Guid.NewGuid();
        var pointId = Guid.NewGuid();
        var emptyId = Guid.NewGuid();
        var missingId = Guid.NewGuid();
        var start = DateTimeOffset.UnixEpoch;
        var chunks = TimeSeries<double>.Create(Granularity.Hour);
        var points = TimeSeries<double>.CreateIrregular();
        for (var i = 0; i <= 2050; i++)
        {
            chunks.Set(start.AddHours(i), i == 1 ? 0 : i);
            if (i != 17)
                points.Set(start.AddHours(i), -i);
        }
        var upper = start.AddHours(2050);
        points.Set(upper.AddTicks(-10), 42);
        await db.SaveSeriesAsync(chunkId, chunks);
        await db.SaveSeriesAsync(pointId, points, SeriesStorage.Points);
        await db.SaveSeriesAsync(emptyId, TimeSeries<double>.Create(Granularity.Hour));

        var ids = new[] { chunkId, pointId, emptyId, missingId };
        var from = start.AddTicks(1).ToOffset(TimeSpan.FromHours(2));
        var to = upper.AddTicks(-9);
        var actualChunks = new List<Point>();
        var actualPoints = new List<Point>();
        DateTimeOffset? previous = null;
        var pages = 0;
        await foreach (var page in db.CreateSeriesDataSource().ReadAsync(ids, from, to, default))
        {
            pages++;
            page.Inputs.Keys.Should().BeEquivalentTo(ids);
            page.Inputs[emptyId].Should().BeEmpty();
            page.Inputs[missingId].Should().BeEmpty();
            var chunkPage = page.Inputs[chunkId].ToArray();
            var pointPage = page.Inputs[pointId].ToArray();
            var timestamps = chunkPage.Concat(pointPage).Select(p => p.Timestamp).ToArray();
            timestamps.Should().NotBeEmpty();
            if (previous is { } last)
                timestamps.Min().Should().BeAfter(last);
            previous = timestamps.Max();
            actualChunks.AddRange(chunkPage);
            actualPoints.AddRange(pointPage);
        }

        pages.Should().BeGreaterThan(1);
        actualChunks.Should().Equal(chunks.GetUtcPoints().Where(p => p.Timestamp >= from && p.Timestamp < to));
        actualPoints.Should().Equal(points.GetUtcPoints().Where(p => p.Timestamp >= from && p.Timestamp < to));
    }

    [Theory]
    [InlineData(SeriesStorage.Chunks, SeriesStorage.Chunks)]
    [InlineData(SeriesStorage.Points, SeriesStorage.Points)]
    [InlineData(SeriesStorage.Chunks, SeriesStorage.Points)]
    public async Task StoredFormulaMatchesInMemoryRollupAcrossPages(SeriesStorage leftStorage, SeriesStorage rightStorage)
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
        var leftId = Guid.NewGuid();
        var rightId = Guid.NewGuid();
        var start = DateTimeOffset.UnixEpoch;
        var left = TimeSeries<double>.Create(Granularity.Hour);
        var right = TimeSeries<double>.Create(Granularity.Hour);
        for (var i = 0; i < 1040; i++)
        {
            left.Set(start.AddHours(i), 2);
            if (i % 3 != 0)
                right.Set(start.AddHours(i), 5);
        }
        await db.SaveSeriesAsync(leftId, left, leftStorage);
        await db.SaveSeriesAsync(rightId, right, rightStorage);

        var plan = FormulaEngine.FromBindings([
            new(leftId, "load", Granularity.Hour),
            new(rightId, "solar", Granularity.Hour)
        ]).Compile("sum(load - solar, 1d)", new FormulaOptions(MissingValuePolicy.UnionWithZero));
        var from = start.AddHours(2);
        var to = start.AddHours(1030);
        var expected = FormulaEngine.Evaluate(plan, new Dictionary<Guid, IEnumerable<Point>>
        {
            [leftId] = left.GetUtcPoints().Where(p => p.Timestamp >= from && p.Timestamp < to),
            [rightId] = right.GetUtcPoints().Where(p => p.Timestamp >= from && p.Timestamp < to)
        }).ToArray();

        var actual = new List<Point>();
        await foreach (var point in FormulaEngine.EvaluateAsync(plan, db.CreateSeriesDataSource(), from, to))
            actual.Add(point);

        expected.Should().NotBeEmpty();
        actual.Should().Equal(expected);
    }

    private TestContext CreateContext() => new(new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options);

    private sealed class TestContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.UseAionTimeSeries();
    }
}
