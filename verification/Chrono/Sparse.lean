import Std

namespace Chrono.Sparse

-- none means absent, distinct from a stored zero. Assigning none removes a point.
abbrev Series := Nat → Option Int

structure Change where
  index : Nat
  value : Option Int

def update (s : Series) (c : Change) : Series :=
  fun i => if i = c.index then c.value else s i

def replay (changes : List Change) : Series :=
  changes.foldl update (fun _ => none)

-- The last assignment wins, including removals and repeated indices.
theorem replay_lookup (changes : List Change) (i : Nat) :
    replay changes i = ((changes.reverse.find? (fun c => c.index == i)).bind Change.value) := by
  suffices ∀ s : Series, changes.foldl update s i =
      ((changes.reverse.find? (fun c => c.index == i)).map Change.value).getD (s i) by
    unfold replay
    rw [this]
    cases changes.reverse.find? (fun c => c.index == i) <;> rfl
  induction changes with
  | nil => intro s; rfl
  | cons c cs ih =>
    intro s
    rw [List.foldl_cons, ih, List.reverse_cons, List.find?_append]
    cases cs.reverse.find? (fun x => x.index == i) with
    | some _ => rfl
    | none =>
      by_cases h : c.index = i
      · simp [update, h]
      · simp [update, h, Ne.symm h]

end Chrono.Sparse
