import Extracted
import CIL.Verification

/-! Relates the compiled sequential decrement to the natural-number rundown transition. -/
namespace RundownProof
open CIL CIL.Safety

/-- Successful completion consumes one existing admission. -/
def complete (active : Nat) : Nat := active - 1

/- @link {"bind":[{"id":"rundown::complete","source":{
  "symbol":"M:LeanCilExample.RundownLeaf.Complete(System.UInt32)"
}}]} -/
theorem correctness :
    Ensures Extracted.program 0
      (fun args initial => ∃ active : W32,
        args = [.scalar (.i32 active)] ∧ initial = Memory.empty ∧ active.toNat > 0)
      (fun args _ _ values => ∃ active : W32,
        args = [.scalar (.i32 active)] ∧
        values = [.scalar (.i32 (active - 1))] ∧
        (active - 1).toNat = complete active.toNat) := by
  rintro args initial ⟨active, rfl, rfl, positive⟩
  refine ⟨32, Memory.empty.enterActivation.enterActivation,
    [.scalar (.i32 (active - 1))], ?_, active, rfl, rfl, ?_⟩
  · rfl
  · unfold complete
    bv_omega

#print axioms correctness
end RundownProof
