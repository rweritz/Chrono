# Keep the timestamp APIs in parity

The `DateTimeOffset` and `Instant` APIs expose the same time-series features, but independent public types let callers work with their own timestamps and calendars without teaching the core package about NodaTime. A shared generic interface would add a public abstraction without making operations such as local timestamp projection interchangeable. Keep the two APIs separate and check their public call shapes in tests instead.

The reflection test compares `Aion` with `Aion.NodaTime` and `Aion.Assertions` with `Aion.NodaTime.Assertions`. It maps equivalent timestamp, zone, and local-date types and compares public type and member shapes, including named arguments, defaults, and nullability. Timestamp-independent types are shared. `Aion.Formulas` has no NodaTime counterpart and isn't compared. The check adds no published API or dependency and does not replace behavioral tests.

Record each deliberate difference and its reason in the exception list next to the comparison in [`PublicApiParityTest`](https://github.com/rweritz/aion/blob/main/tests/Aion.NodaTime.Assertions.Test/PublicApiParityTest.cs). The test rejects both unlisted differences and exceptions that no longer apply.
