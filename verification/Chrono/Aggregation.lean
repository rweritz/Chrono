import Chrono.PeriodGeometry
import Chrono.Sparse

namespace Chrono.Aggregation
open PeriodGeometry

-- Compute a sparse sum. Empty buckets stay absent even when other sums are zero.
def total (values : List Int) : Option Int :=
  if values.isEmpty then none else some values.sum

def sumBucket (s : Sparse.Series) (indices : List Nat) (width bucket : Int) :=
  total ((indices.filter (fun i : Nat => slot width i == bucket)).filterMap s)

theorem sum_in_interval (s : Sparse.Series) (indices : List Nat) (width bucket : Int)
    (positive : 0 < width) :
    sumBucket s indices width bucket =
      total ((indices.filter (fun i : Nat => decide
        (fromSlot width bucket ≤ i ∧ (i : Int) < fromSlot width bucket + width))).filterMap s) := by
  have membership : (fun i : Nat => slot width i == bucket) =
      (fun i : Nat => decide (fromSlot width bucket ≤ i ∧ (i : Int) < fromSlot width bucket + width)) := by
    funext i
    apply Bool.eq_iff_iff.mpr
    simp only [beq_iff_eq, decide_eq_true_eq, bucket_iff width i bucket positive]
  unfold sumBucket
  rw [membership]

end Chrono.Aggregation
