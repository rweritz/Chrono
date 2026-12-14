import Std

namespace Chrono.PeriodGeometry

-- Work in signed ticks or months relative to the period's UTC anchor.
-- Euclidean division rounds toward negative infinity even before the anchor.
def slot (width offset : Int) := offset / width
def fromSlot (width index : Int) := index * width
def floorOffset (width offset : Int) := fromSlot width (slot width offset)

theorem roundTrip (width index : Int) (positive : 0 < width) :
    slot width (fromSlot width index) = index :=
  Int.mul_ediv_cancel index (by omega)

theorem floor_idempotent (width offset : Int) (positive : 0 < width) :
    floorOffset width (floorOffset width offset) = floorOffset width offset := by
  unfold floorOffset
  rw [roundTrip width _ positive]

theorem bucket_iff (width offset index : Int) (positive : 0 < width) :
    slot width offset = index ↔
      fromSlot width index ≤ offset ∧ offset < fromSlot width index + width :=
  Int.ediv_eq_iff_of_pos positive

end Chrono.PeriodGeometry
