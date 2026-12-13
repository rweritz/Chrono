using System.Security.Cryptography;
using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

// Bind the token to its resource and filters through Data Protection's purpose.
// Binary UUIDs keep 100 columns below Kestrel's default 8 KiB request-line limit.
internal sealed class PageCursor(IDataProtector protector)
{
    private const int MaxPageSize = 500;

    public static bool TryPageSize(string? limit, int defaultSize, out int size)
    {
        size = defaultSize;
        if (limit is not null && (!int.TryParse(limit, out size) || size <= 0))
        {
            return false;
        }

        size = Math.Min(size, MaxPageSize);
        return true;
    }

    public string Encode(VersionPosition position) => Encode(writer => writer.Write(position.RevisionNumber));

    public string Encode(SeriesPosition position) => Encode(writer =>
    {
        writer.Write(position.DisplayName);
        writer.Write(position.Id.ToByteArray());
    });

    public string Encode(WindowPosition position) => Encode(writer =>
    {
        writer.Write(position.After.Ticks);
        foreach (ColumnVersion column in position.Columns)
        {
            writer.Write(column.Id.ToByteArray());
            writer.Write(column.SeriesId.ToByteArray());
            writer.Write(column.VersionId.HasValue);
            if (column.VersionId.HasValue)
            {
                writer.Write(column.VersionId.Value.ToByteArray());
            }
            writer.Write(column.Pinned);
        }
    });

    private string Encode(Action<BinaryWriter> write)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(DateTime.UtcNow.AddMinutes(30).Ticks);
        write(writer);
        return WebEncoders.Base64UrlEncode(protector.Protect(buffer.ToArray()));
    }

    public IResult? Decode(string? cursor, out VersionPosition? position) =>
        Decode(cursor, reader => new VersionPosition(reader.ReadInt32()), out position);

    public IResult? Decode(string? cursor, out SeriesPosition? position) =>
        Decode(cursor, reader => new SeriesPosition(reader.ReadString(), new Guid(reader.ReadBytes(16))), out position);

    public IResult? Decode(string? cursor, out WindowPosition? position) => Decode(cursor, reader =>
    {
        var after = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
        var columns = new List<ColumnVersion>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            columns.Add(new ColumnVersion(new Guid(reader.ReadBytes(16)), new Guid(reader.ReadBytes(16)),
                reader.ReadBoolean() ? new Guid(reader.ReadBytes(16)) : null, reader.ReadBoolean()));
        }

        return new WindowPosition(after, columns.ToArray());
    }, out position);

    private IResult? Decode<T>(string? cursor, Func<BinaryReader, T> read, out T? position) where T : class
    {
        position = null;
        if (cursor is null)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = protector.Unprotect(WebEncoders.Base64UrlDecode(cursor));
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            return Problem(400, "invalid_cursor", "Invalid cursor. Restart from the first page.");
        }

        using var reader = new BinaryReader(new MemoryStream(bytes));
        if (reader.ReadInt64() <= DateTime.UtcNow.Ticks)
        {
            return Problem(410, "cursor_expired", "Cursor expired. Restart from the first page.");
        }

        position = read(reader);
        return null;
    }
}
