namespace Chrono.TimeSeries;

/// <summary>Observation grid or target bucket size. Numeric values are stable for persistence.</summary>
public enum Granularity
{
    NonStandard = 0,
    FiveMinutes = 1,
    QuaterHour = 2,
    HalfHour = 3,
    Hour = 4,
    HalfDay = 5,
    Day = 6,
    Week = 7,
    Month = 8,
    QuaterYear = 9,
    HalfYear = 10,
    Year = 11,
}
