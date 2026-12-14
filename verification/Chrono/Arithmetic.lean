import Chrono.Sparse

namespace Chrono.Arithmetic

def add (union : Bool) (x y : Option Int) : Option Int :=
  match x, y with
  | some a, some b => some (a + b)
  | some a, none | none, some a => if union then some a else none
  | none, none => none

theorem intersection_present (x y : Option Int) :
    (add false x y).isSome = (x.isSome && y.isSome) := by
  cases x <;> cases y <;> rfl

theorem union_present (x y : Option Int) :
    (add true x y).isSome = (x.isSome || y.isSome) := by
  cases x <;> cases y <;> rfl

theorem add_value (union : Bool) (x y : Option Int) (v : Int)
    (present : add union x y = some v) :
    v = x.getD 0 + y.getD 0 := by
  cases union <;> cases x <;> cases y <;> simp_all [add]

end Chrono.Arithmetic
