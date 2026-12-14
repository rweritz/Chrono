import Chrono.Sparse

namespace Chrono.Equivalence

-- Export a bounded window, retaining missing positions as null.
def snapshot {α : Type} (size : Nat) (s : Nat → α) := (List.range size).map s

theorem snapshot_lookup {α : Type} (size : Nat) (s : Nat → α) (i : Nat) (hi : i < size) :
    (snapshot size s)[i]? = some (s i) := by
  simp [snapshot, List.getElem?_range hi]

theorem same_snapshot_iff (size : Nat) (s t : Sparse.Series) :
    snapshot size s = snapshot size t ↔ ∀ i, i < size → s i = t i := by
  constructor
  · intro h i hi
    have lookup := snapshot_lookup size s i hi
    rw [h, snapshot_lookup size t i hi] at lookup
    exact (Option.some.inj lookup).symm
  · intro h
    apply List.map_congr_left
    exact fun i hi => h i (List.mem_range.mp hi)

end Chrono.Equivalence
