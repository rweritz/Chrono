using System.Globalization;

namespace Chrono.Workbench.Persistence;

public static class WorkbenchTimestamp
{
    private static readonly string[] _formats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm'Z'", "yyyy-MM-dd'T'HH:mmzzz"
    ];

    // Reject sub-microsecond ticks before Npgsql can truncate them.
    public static bool TryParse(string? text, out DateTimeOffset utc)
    {
        utc = default;
        // The F specifier also matches zero digits after a decimal point.
        int dot = text?.IndexOf('.') ?? -1;
        if (dot >= 0 && (dot + 1 == text!.Length || !char.IsAsciiDigit(text[dot + 1])))
            return false;
        return DateTimeOffset.TryParseExact(text, _formats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc)
            && utc.UtcTicks % TimeSpan.TicksPerMicrosecond == 0;
    }
}
