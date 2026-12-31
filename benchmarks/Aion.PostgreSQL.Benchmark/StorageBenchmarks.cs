using Aion.EntityFrameworkCore.PostgreSQL;
using BenchmarkDotNet.Attributes;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aion.PostgreSQL.Benchmark;

public class StorageBenchmarks
{
    private const int SlotCount = 16_512;
    private const int AppendCount = 64;
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly DateTimeOffset RangeStart = Start.AddDays(3);
    private static readonly TimeSeriesPoint<double>[] Correction = [new(RangeStart, -1)];
    private readonly TimeSeriesPoint<double>[][] _appends = Enumerable.Range(0, AppendCount)
        .Select(i => new TimeSeriesPoint<double>[] { new(Timestamp(SlotCount + i), i) })
        .ToArray();
    private readonly string _databaseName = $"aion_bench_{Guid.NewGuid():N}";
    private readonly Guid _seriesId = Guid.NewGuid();
    private string? _adminConnectionString;
    private DbContextOptions<StorageContext> _options = null!;
    private NpgsqlDataSource? _dataSource;
    private StorageContext _context = null!;
    private TimeSeries<double> _source = null!;

    [Params(SeriesStorage.Chunks, SeriesStorage.Points)]
    public SeriesStorage Layout { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var connectionString = Environment.GetEnvironmentVariable("AION_BENCH_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Set AION_BENCH_POSTGRES to a PostgreSQL 14+ connection with CREATEDB.");

        var admin = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        ExecuteAdmin(admin.ConnectionString, $"CREATE DATABASE {_databaseName}");
        _adminConnectionString = admin.ConnectionString;

        try
        {
            var database = new NpgsqlConnectionStringBuilder(connectionString) { Database = _databaseName };
            _dataSource = NpgsqlDataSource.Create(database.ConnectionString);
            _options = new DbContextOptionsBuilder<StorageContext>().UseNpgsql(_dataSource).Options;
            _context = CreateContext();
            _context.Database.EnsureCreated();
            _source = TimeSeries<double>.Create(Granularity.FiveMinutes);
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (slot % 4 != 1)
                    _source.Set(Timestamp(slot), (slot % 317) / 100d);
            }
            BulkSave().GetAwaiter().GetResult();
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [IterationSetup(Target = nameof(BulkSave))]
    public void ResetBulkSave() => _context.DeleteSeriesAsync(_seriesId).GetAwaiter().GetResult();

    [IterationSetup(Targets = [nameof(SinglePointUpdate), nameof(RepeatedAppends)])]
    public void ResetWrites() => BulkSave().GetAwaiter().GetResult();

    [Benchmark]
    public Task BulkSave() => _context.SaveSeriesAsync(_seriesId, _source, Layout);

    [Benchmark]
    public Task<TimeSeries<double>?> RangeRead() => _context.LoadSeriesAsync(_seriesId, RangeStart, RangeStart.AddDays(1));

    [Benchmark]
    public Task<TimeSeries<double>?> FullRead() => _context.LoadSeriesAsync(_seriesId);

    [Benchmark]
    public Task SinglePointUpdate() => _context.UpsertPointsAsync(_seriesId, Correction);

    [Benchmark]
    public async Task RepeatedAppends()
    {
        foreach (var point in _appends)
            await _context.UpsertPointsAsync(_seriesId, point);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        try
        {
            _context?.Dispose();
            _dataSource?.Dispose();
        }
        finally
        {
            if (_adminConnectionString is { } connectionString)
            {
                ExecuteAdmin(connectionString, $"DROP DATABASE {_databaseName} WITH (FORCE)");
                _adminConnectionString = null;
            }
        }
    }

    internal StorageContext CreateContext() => new(_options);

    private static DateTimeOffset Timestamp(int slot) => Start.AddMinutes(5L * slot);

    private static void ExecuteAdmin(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    internal sealed class StorageContext(DbContextOptions<StorageContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.UseAionTimeSeries();
    }
}
