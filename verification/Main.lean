import Chrono
import Lean.Data.Json

open Chrono Lean
open Chrono.Equivalence (snapshot)

-- Each row starts a fresh series. Record observations after every write.
def stepCase (last : Nat) (initial : Int) (writes : List (Stepwise.Segment Int last)) : Json := Id.run do
  let mut points := Stepwise.canonical last (fun _ => initial)
  let mut steps := #[]
  for w in writes do
    points := Stepwise.write initial points w
    steps := steps.push <| Json.mkObj [
      ("start", toJson w.a), ("endExclusive", toJson w.b), ("value", toJson w.value),
      ("reads", toJson (snapshot (last + 1) (Stepwise.read initial points))),
      ("points", toJson (snapshot (last + 1) points))]
  return Json.mkObj [("initial", toJson initial), ("size", toJson (last + 1)), ("steps", toJson steps)]

def smallWrites : List (Stepwise.Segment Int 2) := Id.run do
  let mut writes := []
  for a in List.range 3 do
    for b in List.range 4 do
      if h : a < b ∧ b ≤ 3 then
        for v in [-1, 2] do
          writes := ⟨a, b, v, h.1, h.2⟩ :: writes
  return writes.reverse

def stepCases : List Json :=
  [stepCase 0 0 [⟨0, 1, -3, by decide, by decide⟩],
   stepCase 3 1 [⟨0, 1, 2, by decide, by decide⟩],
   stepCase 5 7 [⟨1, 5, 0, by decide, by decide⟩, ⟨2, 4, -8, by decide, by decide⟩,
                 ⟨0, 3, -8, by decide, by decide⟩, ⟨3, 6, -8, by decide, by decide⟩]] ++
  smallWrites.flatMap fun x => smallWrites.map fun y => stepCase 2 0 [x, y]

-- Fixed periods use ticks from their anchor. Calendar periods use whole months.
def geometryCases : List Json :=
  let minute : Int := 600000000
  let periods : List (String × Int × Bool) :=
    [("FiveMinutes", 5 * minute, false), ("QuaterHour", 15 * minute, false),
     ("HalfHour", 30 * minute, false), ("Hour", 60 * minute, false),
     ("HalfDay", 720 * minute, false), ("Day", 1440 * minute, false),
     ("Week", 10080 * minute, false), ("Month", 1, true),
     ("QuaterYear", 3, true), ("HalfYear", 6, true), ("Year", 12, true)]
  periods.flatMap fun (period, width, months) =>
    [-width - 1, -width, -1, 0, 1, width - 1, width, width + 1].eraseDups.map fun offset =>
      Json.mkObj [("period", toJson period), ("months", toJson months), ("offset", toJson offset),
        ("slot", toJson (PeriodGeometry.slot width offset)),
        ("floor", toJson (PeriodGeometry.floorOffset width offset))]

-- Nine five-minute slots span three quarter-hour buckets.
def sparseCase (left right : List Sparse.Change) : Json :=
  let x := Sparse.replay left
  let y := Sparse.replay right
  let changes := fun (cs : List Sparse.Change) => cs.map fun c =>
    Json.mkObj [("index", toJson c.index), ("value", toJson c.value)]
  let sums := snapshot 3 fun i => Aggregation.sumBucket x (List.range 9) 3 i
  let add := fun union => snapshot 9 fun i => Arithmetic.add union (x i) (y i)
  Json.mkObj [("left", toJson (changes left)), ("right", toJson (changes right)),
    ("leftReads", toJson (snapshot 9 x)), ("rightReads", toJson (snapshot 9 y)),
    ("intersection", toJson (add false)), ("union", toJson (add true)), ("sums", toJson sums)]

def sparseCases : List Json :=
  [sparseCase [] [],
   sparseCase [⟨4, some 0⟩] [],
   sparseCase [] [⟨7, some 1⟩],
   sparseCase [⟨8, some 4⟩, ⟨0, some 3⟩, ⟨2, some (-3)⟩, ⟨8, some 0⟩]
              [⟨0, some (-3)⟩, ⟨5, some 6⟩, ⟨8, some 1⟩],
   sparseCase [⟨1, some 7⟩, ⟨3, some 2⟩, ⟨1, none⟩, ⟨6, some (-5)⟩, ⟨5, some 9⟩]
              [⟨3, some 6⟩, ⟨6, some 0⟩, ⟨3, none⟩, ⟨3, some (-2)⟩],
   sparseCase [⟨0, some 10⟩, ⟨2, some 4⟩, ⟨3, some 1⟩, ⟨6, some 2⟩, ⟨8, some (-3)⟩]
              [⟨1, some (-4)⟩, ⟨4, some 4⟩, ⟨7, some 3⟩]]

def main (args : List String) : IO Unit := do
  unless args == ["--check"] || args == ["--write"] do
    throw <| IO.userError "Usage: lake exe vectors (--check | --write)"
  for (name, rows) in [("stepwise", stepCases), ("geometry", geometryCases), ("sparse", sparseCases)] do
    let path := s!"vectors/{name}.json"
    let data := "[\n" ++ String.intercalate ",\n" (rows.map Json.compress) ++ "\n]\n"
    if args == ["--write"] then
      IO.FS.writeFile path data
    else unless (← IO.FS.readFile path) == data do
      throw <| IO.userError s!"Stale {path}. Run lake exe vectors --write and review the diff."
    IO.println s!"{path} ({rows.length} cases)"
