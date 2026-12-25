# Verifying Chrono with Lean and .NET

Lean checks general statements about reference algorithms. The .NET tests
run the production library on concrete inputs and compare its observations
with those algorithms. This gives us two separate ways to find a regression.
A change can break a proof, or the library can disagree with a proven model.

## Run the checks

From the repository root, run the comparisons with the .NET 10 SDK.

```sh
dotnet test tests/Chrono.TimeSeries.Test -c Release --filter FullyQualifiedName~LeanReferenceTest
```

Omit the filter to run the full time-series suite. The test project copies
the committed [JSON files](vectors/) into its output directory, so .NET
developers can run the tests without a Lean installation.

To check the proofs and reproduce the expected values, install
[Lean via elan](https://lean-lang.org/install/) and run these commands from
the repository root. The [toolchain file](lean-toolchain) selects Lean 4.19.0.
The package uses only the libraries shipped with Lean.

```sh
cd verification
lake build
lake exe vectors --check
```

The default build compiles the [reference modules](Chrono.lean) and the
[generator](Main.lean). Lean checks each proof as it compiles the module.
The Lake configuration treats warnings as errors, including the warning for
an unfinished proof using `sorry`. The second command computes each JSON
file in memory and compares it byte for byte with the committed file.
A missing or stale file fails the command.

In [CI](../.github/workflows/ci.yml), the Lean job checks the proofs and
the freshness of the files. The existing .NET job runs the comparisons
against the same commit in parallel. Both checks matter. A passing .NET
run alone can still be using old expected values.

## Follow one write from proof to test

Consider four five-minute slots with initial value 1. We call
`SetSegment(00:00, 00:05, 2)`. The end is exclusive. The second row in
[stepwise.json](vectors/stepwise.json) contains the following data, shown
here with whitespace added.

```json
{
  "initial": 1,
  "size": 4,
  "steps": [
    {
      "start": 0, "endExclusive": 1, "value": 2,
      "reads": [2, 1, 1, 1],
      "points": [2, 1, null, 1]
    }
  ]
}
```

The `null` at slot 2 means there is no stored change-point. Reading that
slot still gives 1. Slot 3 must be stored because it is the last boundary.

1. In [Stepwise.lean](Chrono/Stepwise.lean), `Segment` carries proofs that
   the interval is nonempty and lies within slots 0 through `last`.
   `denseWrite` specifies the result independently at each slot.
2. `edit` removes covered points, starts the new value and restores the
   previous logical value at the exclusive end when it lies in range.
   `read_edit` proves by induction on the slot that the result agrees
   with the dense assignment. Omitting restoration would give
   `[2, 2, 2, 1]`. The theorem `missing_restore_is_wrong` proves the
   contradiction at slot 1 for that deliberately broken variant.
3. `compact_eq` proves that removing redundant points yields exactly the
   two boundaries and internal changes, with a single boundary for a
   one-slot series. `read_canonical` proves that decoding this representation
   recovers the logical values.
4. `Matches` requires both correct reads and exact stored points at every
   in-range slot. `write_correct` combines the preceding results for one
   write. `history_correct` applies induction over a list of writes.
   The empty history preserves agreement. For a nonempty history the first
   write preserves agreement, so the induction hypothesis applies to the
   remaining writes. `series_correct` starts this argument from a constant
   constructor for any positive fixed size and any type with decidable equality.
5. The generator's `stepCase` runs `Stepwise.write` and exports the results
   of `read` and the optional stored points after every write. It serializes
   **values**, not proof terms. The [xUnit tests](../tests/Chrono.TimeSeries.Test/LeanReferenceTest.cs)
   replay each history on all three regular profiles of `TimeSeries<int>`.
   They compare reads and explicit points, then convert the Lean markers
   into maximal runs for comparison with `GetRuns()`. A redundant final
   boundary is omitted and the final run ends one slot past the last read.

The 147 histories include every ordered pair of nonempty writes over three
slots using values −1 and 2, plus a single-slot range, the restoration case
above and an overlapping sequence that ends with a uniform series.

## Other proofs and their .NET comparisons

| Lean module | What the proof establishes | What xUnit checks |
| --- | --- | --- |
| [PeriodGeometry](Chrono/PeriodGeometry.lean) | For positive widths, encoding a slot then decoding it recovers the index. Flooring twice is equivalent to flooring once. A slot contains exactly the offsets in its half-open interval. | `FromSlot`, `ToSlot`, `FloorToBucket` and `IsAligned` on 85 cases across all 11 standard periods. |
| [Sparse](Chrono/Sparse.lean) | Looking up a replayed history agrees with the last assignment at that index. Removal assigns absence, even if a value existed earlier. | Replay assignments and removals on the three regular profiles. Compare reads, presence and ordered explicit points. |
| [Arithmetic](Chrono/Arithmetic.lean) | Intersection addition requires both operands. Union requires at least one. Each present result equals the sum with missing operands replaced by zero. | Compare `TimeSeriesMath.Add` for both policies on all nine ordered pairs of regular profiles. |
| [Aggregation](Chrono/Aggregation.lean) | Selecting by quotient gives the same sparse sum as filtering by the bucket's half-open interval. The model omits empty buckets and preserves zero sums. | Compare `TimeSeriesAggregation.Sum` from five-minute slots to quarter-hour buckets on each left input. |
| [Equivalence](Chrono/Equivalence.lean) | Two sparse snapshots are equal exactly when their optional values agree at every index in the exported window. | Compare each backend with the same expected window, including absent slots, and check enumeration for extra points. |

[geometry.json](vectors/geometry.json) expresses offsets and floors in ticks
for fixed periods and whole months for calendar periods. The C# adapter uses
the Unix epoch as the anchor except for weeks, which start on Monday
1970-01-05 UTC. The negative cases exercise rounding down before the anchor.

[sparse.json](vectors/sparse.json) has six pairs of histories. A change
with a null value removes a point. The two read arrays and the addition
results cover nine five-minute slots. The three sums cover the corresponding
quarter-hour buckets. A null result means absence, distinct from a stored 0.

## Change a contract or investigate a failure

- **Proof failure** — open the reported theorem and inspect the remaining
  goal. Check the contract and assumptions before changing the implementation.
- **Stale output** — after an intentional model or case change, run
  `lake exe vectors --write` in this directory, review `git diff -- vectors`,
  then rerun `--check` and the .NET tests. Commit the reviewed JSON together
  with the model changes. Keep generated files out of manual edits.
- **.NET mismatch** — use the zero-based case and write numbers or period
  and offset in the assertion message. Compare the JSON row with the C#
  operation and the Lean definition. Check the timestamp conversion,
  interval endpoints and absence handling before deciding which side to fix.

To inspect the foundational assumptions behind a theorem after building,
run the following from this directory in a POSIX shell.

```sh
lake env lean --stdin <<'LEAN'
import Chrono
#print axioms Chrono.Stepwise.series_correct
LEAN
```

Lean reports `propext`, `Classical.choice` and `Quot.sound` for this theorem.
An unfinished proof would introduce `sorryAx`.

## Limits

The proofs apply to Lean definitions. The comparisons sample the C# library
and also exercise the JSON and timestamp adapters. They do not prove the
C# implementation or the adapters correct. The stepwise model excludes
range expansion, invalid writes and clearing. The geometry proof works in
signed integer offsets and assumes the correct anchor and period width.
It does not formalize the Gregorian calendar. Arithmetic uses unbounded
integers with small test values that fit in .NET `int`. Overflow,
floating-point behavior and other operations are outside these claims.
