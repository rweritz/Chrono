# Aion.NodaTime.Generation

Generate deterministic Aion series with `Instant`, `LocalDate` and `DateTimeZone`, without installing a testing package.

```bash
dotnet add package Aion.NodaTime.Generation
```

```csharp
using Aion;
using Aion.NodaTime.Generation;
using NodaTime;

var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var hourly = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 1)
    .WithTimeZone(berlin)
    .DuringLocalDay(new LocalDate(2026, 10, 25));
var observations = hourly.Build(); // 25 hourly observations, with both instants of 02:00
```

The result retains the supplied zone and its rules. UTC is the default. `Instant` inputs must be in UTC years 1 through 9999 and have exact 100-nanosecond precision. Builders are immutable: capture configuration calls' return values and reuse them to build independent series with the same seed and snapshotted inputs.
