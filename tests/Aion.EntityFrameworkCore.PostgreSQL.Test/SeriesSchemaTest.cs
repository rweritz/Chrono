using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Aion.EntityFrameworkCore.PostgreSQL.Test;

public sealed class SeriesSchemaTest(PostgreSqlFixture postgres) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task ConsumerMigrationCreatesBothLayoutsAndAllowsReferencesToTheHeader()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options;
        await using var db = new ConsumerContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel());
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations, model);
        await db.GetService<IMigrationCommandExecutor>()
            .ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>(), new MigrationExecutionState(),
                commitTransaction: true);

        var seriesId = Guid.NewGuid();
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Add(new SeriesHeader { Id = seriesId, Granularity = Granularity.FiveMinutes });
        db.Add(new SeriesChunk { SeriesId = seriesId, ChunkStart = start, Values = [0, null, 2.5] });
        db.Add(new SeriesPoint { SeriesId = seriesId, Timestamp = start, Value = 3.5 });
        db.Add(new ConsumerRecord { SeriesId = seriesId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var header = await db.Set<ConsumerRecord>().Select(record => record.Series).SingleAsync();
        header.Id.Should().Be(seriesId);
        header.ChunkSize.Should().Be(1024);
        (await db.Set<SeriesChunk>().FindAsync(seriesId, start))!.Values.Should().Equal(0, null, 2.5);
        (await db.Set<SeriesPoint>().FindAsync(seriesId, start))!.Value.Should().Be(3.5);
        var compression = await db.Database.SqlQueryRaw<string>("""
            SELECT attcompression::text AS "Value"
            FROM pg_attribute
            WHERE attrelid = 'aion_series_chunks'::regclass AND attname = 'values'
            """).SingleAsync();
        compression.Should().Be("l");

        db.Add(new ConsumerRecord { SeriesId = Guid.NewGuid() });
        var write = async () => await db.SaveChangesAsync();
        var failure = await write.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public void SelectingPointsAsTheDefaultProducesNoMigrationOperations()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql(postgres.ConnectionString).Options;
        using var chunks = new ConsumerContext(options);
        using var points = new PointsConsumerContext(options);
        var initialModel = chunks.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var changedModel = points.GetService<IDesignTimeModel>().Model.GetRelationalModel();

        points.GetService<IMigrationsModelDiffer>().GetDifferences(initialModel, changedModel).Should().BeEmpty();
    }

    private class ConsumerContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            MapAion(modelBuilder);
            modelBuilder.Entity<ConsumerRecord>().HasOne(record => record.Series).WithMany()
                .HasForeignKey(record => record.SeriesId);
        }

        protected virtual void MapAion(ModelBuilder modelBuilder) => modelBuilder.UseAionTimeSeries();
    }

    private sealed class PointsConsumerContext(DbContextOptions options) : ConsumerContext(options)
    {
        protected override void MapAion(ModelBuilder modelBuilder) =>
            modelBuilder.UseAionTimeSeries(options => options.DefaultStorage = SeriesStorage.Points);
    }

    private sealed class ConsumerRecord
    {
        public int Id { get; set; }
        public Guid SeriesId { get; set; }
        public SeriesHeader Series { get; set; } = null!;
    }
}
