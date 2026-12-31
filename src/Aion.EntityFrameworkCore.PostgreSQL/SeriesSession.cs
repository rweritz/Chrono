using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Aion.EntityFrameworkCore.PostgreSQL;

internal sealed class SeriesSession(DbContext context, NpgsqlConnection connection, NpgsqlTransaction transaction)
{
    public NpgsqlConnection Connection { get; } = connection;
    public string Headers { get; } = Table<SeriesHeader>(context);
    private string Chunks { get; } = Table<SeriesChunk>(context);
    private string Points { get; } = Table<SeriesPoint>(context);

    public (string Table, string TimeColumn, string ValueColumn, bool IsChunked) LayoutFor(SeriesStorage storage) =>
        storage switch
        {
            SeriesStorage.Chunks => (Chunks, "chunk_start", "\"values\"", true),
            SeriesStorage.Points => (Points, "timestamp", "value", false),
            _ => throw new InvalidOperationException($"Unknown series storage layout {storage}."),
        };

    public NpgsqlCommand Command(string sql, Guid id)
    {
        var command = new NpgsqlCommand(sql, Connection, transaction);
        command.Parameters.AddWithValue("id", id);
        return command;
    }

    public static async Task<TResult> RunAsync<TResult>(DbContext context, bool write,
        Func<SeriesSession, Task<TResult>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var database = context.Database;
        if (database.GetDbConnection() is not NpgsqlConnection connection)
            throw new InvalidOperationException("Aion series storage requires an Npgsql context.");

        await database.OpenConnectionAsync(cancellationToken);
        try
        {
            var caller = database.CurrentTransaction;
            if (caller is null)
            {
                await using var owned = await database.BeginTransactionAsync(
                    write ? System.Data.IsolationLevel.ReadCommitted : System.Data.IsolationLevel.RepeatableRead,
                    cancellationToken);
                var result = await Execute(owned);
                await owned.CommitAsync(cancellationToken);
                return result;
            }

            if (!write)
                return await Execute(caller);

            var savepoint = $"aion_{Guid.NewGuid():N}";
            await caller.CreateSavepointAsync(savepoint, cancellationToken);
            try
            {
                var result = await Execute(caller);
                await caller.ReleaseSavepointAsync(savepoint, cancellationToken);
                return result;
            }
            catch
            {
                await caller.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                await caller.ReleaseSavepointAsync(savepoint, CancellationToken.None);
                throw;
            }
        }
        finally
        {
            await database.CloseConnectionAsync();
        }

        Task<TResult> Execute(IDbContextTransaction scope) =>
            operation(new(context, connection, (NpgsqlTransaction)scope.GetDbTransaction()));
    }

    public async Task<SeriesRevision?> ReadHeaderAsync(Guid id, bool lockHeader, CancellationToken cancellationToken)
    {
        await using var command = Command($"""
            SELECT granularity, time_zone_id, storage, chunk_size, is_utc_rollup, xmin
            FROM {Headers} WHERE id = @id{(lockHeader ? " FOR SHARE" : "")}
            """, id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(new SeriesHeader
            {
                Id = id,
                Granularity = (Granularity)reader.GetInt32(0),
                TimeZoneId = reader.IsDBNull(1) ? null : reader.GetString(1),
                Storage = (SeriesStorage)reader.GetInt32(2),
                ChunkSize = reader.GetInt32(3),
                IsUtcRollup = reader.GetBoolean(4),
            }, reader.GetFieldValue<uint>(5))
            : null;
    }

    private static string Table<TEntity>(DbContext context)
    {
        var entity = context.Model.FindEntityType(typeof(TEntity))
            ?? throw new InvalidOperationException("Configure the context model with UseAionTimeSeries.");
        return context.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
    }
}

internal readonly record struct SeriesRevision(SeriesHeader Header, uint Version);
