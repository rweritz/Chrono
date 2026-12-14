import Std

/- Chrono's fixed-range segment writes. Slots run from 0 through last.
   The write interval includes a and excludes b. -/
namespace Chrono.Stepwise

variable {α : Type} {last : Nat}

structure Segment (α : Type) (last : Nat) where
  a : Nat
  b : Nat
  value : α
  nonempty : a < b
  bounded : b ≤ last + 1

-- The contract, independent of how change-points are stored.
def denseWrite (w : Segment α last) (d : Nat → α) (i : Nat) : α :=
  if w.a ≤ i ∧ i < w.b then w.value else d i

abbrev Points (α : Type) := Nat → Option α

-- A slot with no stored point inherits the previous slot's value.
def read (initial : α) (p : Points α) : Nat → α
  | 0 => (p 0).getD initial
  | i + 1 => (p (i + 1)).getD (read initial p i)

-- SetSlotRange before compression. The flag lets us test a broken variant.
def edit (restore : Bool) (initial : α) (w : Segment α last)
    (p : Points α) (i : Nat) : Option α :=
  if w.a ≤ i ∧ i < w.b then
    if i = w.a ∨ i = last then some w.value else none
  else if restore ∧ i = w.b ∧ i ≤ last then
    some (read initial p i)
  else p i

theorem read_edit (initial : α) (w : Segment α last) (p : Points α)
    (i : Nat) (hi : i ≤ last) :
    read initial (edit true initial w p) i =
      denseWrite w (read initial p) i := by
  have hab := w.nonempty
  induction i with
  | zero =>
    by_cases h : w.a = 0
    · simp [read, edit, denseWrite, h, show 0 < w.b by omega]
    · simp [read, edit, denseWrite, h, show 0 ≠ w.b by omega]
  | succ i ih =>
    have prev := ih (by omega)
    by_cases inside : w.a ≤ i + 1 ∧ i + 1 < w.b
    · by_cases stored : i + 1 = w.a ∨ i + 1 = last
      · simp [read, edit, denseWrite, inside, stored]
      · have prevInside : w.a ≤ i ∧ i < w.b := by omega
        rw [read, prev]
        simp [edit, denseWrite, inside, stored, prevInside]
    · by_cases resume : i + 1 = w.b
      · rw [read]
        simp [edit, denseWrite, inside, resume, show w.b ≤ last by omega]
      · have prevOutside : ¬ (w.a ≤ i ∧ i < w.b) := by omega
        rw [read, prev, denseWrite, denseWrite, if_neg prevOutside, if_neg inside]
        simp [edit, inside, resume, read]

variable [DecidableEq α]

-- Preserve boundaries and drop internal points equal to the prior value.
def compact (initial : α) (last : Nat) (p : Points α) : Points α
  | 0 => some (read initial p 0)
  | i + 1 =>
    if i + 1 = last then some (read initial p (i + 1))
    else if p (i + 1) = some (read initial p i) then none
    else p (i + 1)

-- The exact change-points required by a dense series.
def canonical (last : Nat) (d : Nat → α) : Points α
  | 0 => some (d 0)
  | i + 1 =>
    if i + 1 = last ∨ d (i + 1) ≠ d i then some (d (i + 1)) else none

theorem compact_eq (initial : α) (last : Nat) (p : Points α) :
    compact initial last p = canonical last (read initial p) := by
  funext i
  cases i with
  | zero => rfl
  | succ i =>
    by_cases boundary : i + 1 = last
    · simp [compact, canonical, boundary]
    · cases h : p (i + 1) with
      | none => simp [compact, canonical, boundary, read, h]
      | some v =>
        by_cases same : v = read initial p i <;>
          simp [compact, canonical, boundary, read, h, same]

theorem read_canonical (initial : α) (last : Nat) (d : Nat → α) (i : Nat) :
    read initial (canonical last d) i = d i := by
  induction i with
  | zero => rfl
  | succ i ih =>
    rw [read, ih, canonical]
    split
    · rfl
    · simp_all

def write (initial : α) (p : Points α) (w : Segment α last) : Points α :=
  compact initial last (edit true initial w p)

def Matches (initial : α) (last : Nat) (p : Points α) (d : Nat → α) : Prop :=
  ∀ i, i ≤ last → read initial p i = d i ∧ p i = canonical last d i

-- A canonical encoding of the correct in-range values meets both obligations.
theorem matches_of_agree (initial : α) (last : Nat) (f d : Nat → α)
    (agree : ∀ i, i ≤ last → f i = d i) :
    Matches initial last (canonical last f) d := by
  intro i hi
  constructor
  · rw [read_canonical, agree i hi]
  · cases i with
    | zero => simp [canonical, agree 0 hi]
    | succ i => simp [canonical, agree (i+1) hi, agree i (by omega)]

-- Only agreement of reads is needed as a precondition for one write.
theorem write_correct (initial : α) (p : Points α) (d : Nat → α)
    (w : Segment α last)
    (agree : ∀ i, i ≤ last → read initial p i = d i) :
    Matches initial last (write initial p w) (denseWrite w d) := by
  rw [write, compact_eq]
  apply matches_of_agree
  intro i hi
  rw [read_edit initial w p i hi]
  simp [denseWrite, agree i hi]

-- Induction over a chronological list of writes.
theorem history_correct (initial : α) (p : Points α) (d : Nat → α)
    (ws : List (Segment α last)) (h : Matches initial last p d) :
    Matches initial last (ws.foldl (write initial) p)
      (ws.foldl (fun old w => denseWrite w old) d) := by
  induction ws generalizing p d with
  | nil => exact h
  | cons w rest ih =>
    apply ih
    exact write_correct initial p d w (fun i hi => (h i hi).1)

-- From a constant constructor, for every range length and finite history.
theorem series_correct (initial : α) (ws : List (Segment α last)) :
    Matches initial last
      (ws.foldl (write initial) (canonical last (fun _ => initial)))
      (ws.foldl (fun old w => denseWrite w old) (fun _ => initial)) := by
  apply history_correct
  exact matches_of_agree initial last _ _ (by intros; rfl)

-- Four slots, initially all 1. Write 2 into [0,1).
def first : Segment Nat 3 := ⟨0, 1, 2, by decide, by decide⟩
def start := canonical 3 (fun _ => 1)
def exampleReads (restore : Bool) :=
  let points := compact 1 3 (edit restore 1 first start)
  (List.range 4).map (read 1 points)

#guard exampleReads true == [2, 1, 1, 1]
#guard exampleReads false == [2, 2, 2, 1]

-- A failed proof attempt alone is inconclusive. Slot 1 witnesses the error.
theorem missing_restore_is_wrong :
    ¬ Matches 1 3 (compact 1 3 (edit false 1 first start))
      (denseWrite first (fun _ => 1)) := by
  intro matchesAll
  have wrong := (matchesAll 1 (by decide)).1
  change 2 = 1 at wrong
  contradiction

end Chrono.Stepwise
