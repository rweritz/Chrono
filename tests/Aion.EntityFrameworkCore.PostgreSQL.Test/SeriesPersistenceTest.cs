using Aion.NodaTime;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Xunit;

namespace Aion.EntityFrameworkCore.PostgreSQL.Test;

public sealed class SeriesPersistenceTest(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData(SeriesStorage.Chunks)]
    [InlineData(SeriesStorage.Points)]
    public async Task SaveAndLoadPreservesZerosAndHalfOpenRangesAcrossChunkBoundaries(SeriesStorage storage)
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var series = TimeSeries<double>.Create(Granularity.Hour, timeZone: berlin);
        series.Set(Epoch.AddHours(-2), 3);
        series.Set(Epoch.AddHours(-1), 0);
        series.Set(Epoch.AddHours(1), 4);
        series.Set(Epoch.AddHours(2), 5);

        await db.SaveSeriesAsync(id, series, storage);
        var loaded = await db.LoadSeriesAsync(id, Epoch.AddHours(-2).AddTicks(1), Epoch.AddHours(2));

        loaded!.Granularity.Should().Be(Granularity.Hour);
        loaded.CalendarId.Should().Be(berlin.Id);
        loaded.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch.AddHours(-1), 0),
            new TimeSeriesPoint<double>(Epoch.AddHours(1), 4));
    }

    [Fact]
    public async Task ReplacingAMonthlySeriesKeepsItsLayoutUnlessExplicitlyConverted()
    {
        await using var db = CreateContext();
        await using var points = new PointsContext(new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options);
        var id = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Month);
        series.Set(Epoch.AddMonths(-1), 6);
        series.Set(Epoch.AddMonths(1), 8);

        await db.SaveSeriesAsync(id, series);
        db.Add(new ConsumerRecord { Id = Guid.NewGuid(), SeriesId = id });
        await db.SaveChangesAsync();
        await points.SaveSeriesAsync(id, series);
        (await LayoutAsync()).Should().Be(SeriesStorage.Chunks);
        (await points.LoadSeriesAsync(id, to: Epoch))!.GetUtcPoints()
            .Should().Equal(new TimeSeriesPoint<double>(Epoch.AddMonths(-1), 6));

        await points.SaveSeriesAsync(id, series, SeriesStorage.Points);
        (await LayoutAsync()).Should().Be(SeriesStorage.Points);
        (await db.LoadSeriesAsync(id))!.GetUtcPoints().Should().Equal(series.GetUtcPoints());
        await points.SaveSeriesAsync(id, series, SeriesStorage.Chunks);
        (await LayoutAsync()).Should().Be(SeriesStorage.Chunks);
        (await db.LoadSeriesAsync(id, from: Epoch))!.GetUtcPoints()
            .Should().Equal(new TimeSeriesPoint<double>(Epoch.AddMonths(1), 8));

        var emptyId = Guid.NewGuid();
        await points.SaveSeriesAsync(emptyId, TimeSeries<double>.Create(Granularity.Month));
        (await points.Set<SeriesHeader>().AsNoTracking().SingleAsync(h => h.Id == emptyId)).Storage
            .Should().Be(SeriesStorage.Points);
        (await db.LoadSeriesAsync(emptyId))!.GetUtcPoints().Should().BeEmpty();

        async Task<SeriesStorage> LayoutAsync() =>
            (await db.Set<SeriesHeader>().AsNoTracking().SingleAsync(h => h.Id == id)).Storage;
    }

    [Fact]
    public async Task UpsertUsesTheRecordedLayoutInsteadOfTheContextDefault()
    {
        await using var db = CreateContext();
        await using var points = new PointsContext(new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options);
        var id = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 2);
        series.Set(Epoch.AddHours(1), 3);
        await db.SaveSeriesAsync(id, series);

        (await points.LoadSeriesAsync(id))!.GetValues().Should().Equal(2, 3);
        await points.UpsertPointsAsync(id, [new(Epoch, 5)]);

        (await points.LoadSeriesAsync(id))!.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch, 5),
            new TimeSeriesPoint<double>(Epoch.AddHours(1), 3));
    }

    [Fact]
    public async Task ZonedDaysRequirePointsAndRetainBothSidesOfAClockChange()
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var before = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.FromHours(1));
        var after = new DateTimeOffset(2026, 3, 30, 0, 0, 0, TimeSpan.FromHours(2));
        var series = TimeSeries<double>.Create(Granularity.Day, timeZone: berlin);
        series.Set(before, 2);
        series.Set(after, 3);

        var saveChunks = () => db.SaveSeriesAsync(id, series);
        await saveChunks.Should().ThrowAsync<NotSupportedException>().WithMessage("*SeriesStorage.Points*");
        await db.SaveSeriesAsync(id, series, SeriesStorage.Points);
        var loaded = (await db.LoadSeriesAsync(id))!;

        loaded.CalendarId.Should().Be(berlin.Id);
        loaded.GetUtcPoints().Should().Equal(series.GetUtcPoints());
        loaded.GetZonedPoints().Select(p => p.Timestamp.Offset).Should().Equal(before.Offset, after.Offset);
    }

    [Fact]
    public async Task IrregularWritesRejectSubMicrosecondInstantsRatherThanReplacingStoredData()
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var timestamp = Epoch.AddTicks(-10);
        var series = TimeSeries<double>.CreateIrregular();
        series.Set(timestamp, 2);
        var saveChunks = () => db.SaveSeriesAsync(id, series);
        await saveChunks.Should().ThrowAsync<NotSupportedException>().WithMessage("*SeriesStorage.Points*");
        await db.SaveSeriesAsync(id, series, SeriesStorage.Points);
        series.Set(timestamp.AddTicks(1), 3);

        await using var transaction = await db.Database.BeginTransactionAsync();
        var replace = () => db.SaveSeriesAsync(id, series);
        await replace.Should().ThrowAsync<ArgumentException>().WithMessage("*microsecond*");
        (await db.LoadSeriesAsync(id, to: timestamp.AddTicks(1)))!.GetUtcPoints()
            .Should().Equal(new TimeSeriesPoint<double>(timestamp, 2));
        (await db.LoadSeriesAsync(id, from: timestamp.AddTicks(1)))!.GetUtcPoints().Should().BeEmpty();
        await transaction.CommitAsync();
    }

    [Fact]
    public async Task ExplicitNodaTimeUtcRoundTripsOnTheDefaultDailyGrid()
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var series = NodaTimeSeries<double>.Create(Granularity.Day, timeZone: DateTimeZone.Utc);
        series[Instant.FromDateTimeOffset(Epoch)] = 2;

        await db.SaveSeriesAsync(id, series.AsDateTimeOffsetSeries(), SeriesStorage.Chunks);
        var loaded = (await db.LoadSeriesAsync(id))!;

        loaded.CalendarId.Should().Be("UTC");
        loaded.TimeZone.Should().BeSameAs(TimeZoneInfo.Utc);
        loaded.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch, 2));
    }

    [Fact]
    public async Task SaveRejectsNonUtcNodaTimeRulesEvenThroughANativeView()
    {
        await using var db = CreateContext();
        var series = NodaTimeSeries<double>.Create(Granularity.Hour, timeZone: DateTimeZoneProviders.Tzdb["Europe/Berlin"]);
        var save = async () => await db.SaveSeriesAsync(Guid.NewGuid(), series.AsDateTimeOffsetSeries());

        await save.Should().ThrowAsync<NotSupportedException>().WithMessage("*native TimeZoneInfo calendar*");
    }

    [Theory]
    [InlineData(SeriesStorage.Chunks)]
    [InlineData(SeriesStorage.Points)]
    public async Task LoadedUtcDailyRollupStillRefusesRegroupingInAnotherZone(SeriesStorage storage)
    {
        await using var db = CreateContext();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 2);
        series.Set(Epoch.AddHours(1), 3);
        var id = Guid.NewGuid();
        await db.SaveSeriesAsync(id, series.Sum(Granularity.Day), storage);
        var loaded = (await db.LoadSeriesAsync(id))!;

        loaded.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch, 5));
        var regroup = () => loaded.Sum(Granularity.Month, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        regroup.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(SeriesStorage.Chunks)]
    [InlineData(SeriesStorage.Points)]
    public async Task UpsertChangesOnlyAddressedSlotsAndCanCreateANewChunk(SeriesStorage storage)
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 1);
        series.Set(Epoch.AddHours(3), 9);
        await db.SaveSeriesAsync(id, series, storage);

        await db.UpsertPointsAsync(id, [new(Epoch, 3), new(Epoch.AddHours(5), 4),
            new(Epoch.AddHours(1025), 7), new(Epoch, 6)]);
        await db.UpsertPointsAsync(id, [new(Epoch.AddHours(7), 8)]);

        (await db.LoadSeriesAsync(id))!.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch, 6),
            new TimeSeriesPoint<double>(Epoch.AddHours(3), 9), new TimeSeriesPoint<double>(Epoch.AddHours(5), 4),
            new TimeSeriesPoint<double>(Epoch.AddHours(7), 8), new TimeSeriesPoint<double>(Epoch.AddHours(1025), 7));
        var unknown = () => db.UpsertPointsAsync(Guid.NewGuid(), [new(Epoch, 1)]);
        await unknown.Should().ThrowAsync<KeyNotFoundException>();

        var invalid = () => db.UpsertPointsAsync(id, [new(Epoch, 2), new(Epoch.AddMinutes(1), 3)]);
        await invalid.Should().ThrowAsync<ArgumentException>();
        (await db.LoadSeriesAsync(id, to: Epoch.AddHours(1)))!.GetValues().Should().Equal(6);
    }

    [Fact]
    public async Task UpsertFillsAGapInsideAnExistingChunk()
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 2);
        series.Set(Epoch.AddHours(3), 9);
        await db.SaveSeriesAsync(id, series, SeriesStorage.Chunks);

        await db.UpsertPointsAsync(id, [new(Epoch.AddHours(1), 0)]);

        (await db.LoadSeriesAsync(id))!.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch, 2),
            new TimeSeriesPoint<double>(Epoch.AddHours(1), 0), new TimeSeriesPoint<double>(Epoch.AddHours(3), 9));
    }

    [Fact]
    public async Task ConcurrentChunkWritersRetainBothUpdates()
    {
        await using var db = CreateContext();
        await using var other = CreateContext();
        var id = Guid.NewGuid();
        await db.SaveSeriesAsync(id, TimeSeries<double>.Create(Granularity.Hour));
        await using var transaction = await db.Database.BeginTransactionAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await db.UpsertPointsAsync(id, [new(Epoch.AddHours(4), 2)], timeout.Token);
        var update = other.UpsertPointsAsync(id, [new(Epoch.AddHours(8), 3), new(Epoch.AddHours(2), 4)], timeout.Token);
        await transaction.CommitAsync(timeout.Token);
        await update;

        (await db.LoadSeriesAsync(id))!.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Epoch.AddHours(2), 4),
            new TimeSeriesPoint<double>(Epoch.AddHours(4), 2), new TimeSeriesPoint<double>(Epoch.AddHours(8), 3));
    }

    [Theory]
    [InlineData(SeriesStorage.Chunks)]
    [InlineData(SeriesStorage.Points)]
    public async Task CallerRollbackUndoesSeriesWritesAlongsideConsumerChanges(SeriesStorage storage)
    {
        await using var db = CreateContext();
        await using var observer = CreateContext();
        var existingId = Guid.NewGuid();
        var newId = Guid.NewGuid();
        var recordId = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 2);
        await db.SaveSeriesAsync(existingId, series, storage);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.SaveSeriesAsync(newId, series, storage);
            await db.UpsertPointsAsync(newId, [new(Epoch, 5)]);
            await db.DeleteSeriesAsync(existingId);
            db.Add(new ConsumerRecord { Id = recordId, SeriesId = newId });
            await db.SaveChangesAsync();

            (await db.LoadSeriesAsync(newId))!.GetValues().Should().Equal(5);
            (await db.LoadSeriesAsync(existingId)).Should().BeNull();
            (await observer.LoadSeriesAsync(newId)).Should().BeNull();
            await transaction.RollbackAsync();
        }

        (await observer.LoadSeriesAsync(newId)).Should().BeNull();
        (await observer.LoadSeriesAsync(existingId))!.GetValues().Should().Equal(2);
        (await observer.Set<ConsumerRecord>().AnyAsync(r => r.Id == recordId)).Should().BeFalse();

        await db.DeleteSeriesAsync(existingId);
        await db.DeleteSeriesAsync(existingId);
        (await observer.LoadSeriesAsync(existingId)).Should().BeNull();
        (await observer.Set<SeriesChunk>().AnyAsync(r => r.SeriesId == existingId)).Should().BeFalse();
        (await observer.Set<SeriesPoint>().AnyAsync(r => r.SeriesId == existingId)).Should().BeFalse();
    }

    [Fact]
    public async Task LoadUsesTheCallerReadOnlyTransactionWithoutTakingRowLocks()
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series.Set(Epoch, 2);
        await db.SaveSeriesAsync(id, series);

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
        (await db.LoadSeriesAsync(id))!.GetValues().Should().Equal(2);
        await transaction.CommitAsync();
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private PersistenceContext CreateContext() =>
        new(new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options);

    private class PersistenceContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            MapSeries(modelBuilder);
            modelBuilder.Entity<ConsumerRecord>().HasOne<SeriesHeader>().WithMany()
                .HasForeignKey(record => record.SeriesId);
        }

        protected virtual void MapSeries(ModelBuilder modelBuilder) => modelBuilder.UseAionTimeSeries();
    }

    private sealed class PointsContext(DbContextOptions options) : PersistenceContext(options)
    {
        protected override void MapSeries(ModelBuilder modelBuilder) =>
            modelBuilder.UseAionTimeSeries(options => options.DefaultStorage = SeriesStorage.Points);
    }

    private sealed class ConsumerRecord
    {
        public Guid Id { get; set; }
        public Guid SeriesId { get; set; }
    }
}
