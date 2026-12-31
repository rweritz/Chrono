# Give every series a time zone and read points as UTC or zoned

`GetPoints()` returned local offsets in the native API and instants in the NodaTime API, so the same call meant different things. A series could also have no time zone. It behaved like UTC but was a separate state: from half-days onward it used different storage than an explicit UTC series, and the two could not be combined. Every series now has a series time zone, UTC unless the caller chooses one, and both APIs read observations only through `GetUtcPoints()` and `GetZonedPoints()`.

`GetUtcPoints()` is the member a read-only source implements. It returns `DateTimeOffset` values at +00:00 natively and `Instant` values in NodaTime. `GetZonedPoints()` derives local timestamps from the retained rules: a `DateTimeOffset` with the series offset natively and a `ZonedDateTime` in NodaTime. `GetPoints()` and direct enumeration of a series are removed, so every caller states which timestamps it reads. A zone whose rules equal UTC becomes the default UTC zone with the `CalendarId` `"UTC"`, and it keeps the canonical UTC grid and profile storage.

Conversion between the APIs keeps the rules the series was created with. `CalendarId` always names the zone. For non-UTC rules, `TimeZone` returns the zone only when its type belongs to the API in use and is null in the other API. Canonical UTC always returns the API's own UTC zone. Writes, roll-ups, coverage checks and zoned points keep using the retained rules.

## Considered options

- **Keep `GetPoints()` and document each meaning.** Rejected because one name would keep two meanings, and the parity test compares signatures, not behavior.
- **Return a converted zone after conversion**, such as NodaTime's `BclDateTimeZone` for `TimeZoneInfo` rules or a custom `TimeZoneInfo` for NodaTime rules. Rejected because the converted zone can disagree with the rules Aion uses. On Windows, `BclDateTimeZone` reports −10 for `Pacific/Apia` during the 23 hours from 2009-12-31 11:00 UTC, while `TimeZoneInfo` reports −11.
- **Require a zone at conversion and replace the rules.** Rejected because live views share storage, and from half-days onward stored keys are local boundaries under the original rules. Windows and TZDB rules disagree for many zones, such as `America/Sao_Paulo` in 2000, so keys would leave the new grid depending on the operating system.
- **Look up the zone by ID in the other API.** Rejected for the same reason. One ID can carry different rules in each provider.

## Consequences

Callers of `GetPoints()` and code that enumerates a series directly must choose `GetUtcPoints()` or `GetZonedPoints()`. Implementations of the read contracts implement `GetUtcPoints()` instead of `GetPoints()`. This supersedes the canonical unzoned grid and the NodaTime-only zoned enumeration in [ADR 0004](0004-calendar-and-timestamp-apis.md), and removes the point-reading exceptions from [ADR 0006](0006-timestamp-api-parity.md).
