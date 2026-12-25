import Extracted
import CIL.Verification

namespace RundownProof
open CIL CIL.Safety

/- @link {"bind":[{"id":"rundown::complete","source":{
  "symbol":"M:LeanCilExample.RundownLeaf.Complete(System.UInt32)"
}}]} -/
theorem correctness :
    Ensures Extracted.program 0
      (fun args initial => ∃ active : W32,
        args = [.scalar (.i32 active)] ∧ initial = Memory.empty)
      (fun args _ _ values => ∃ active : W32,
        args = [.scalar (.i32 active)] ∧ values = [.scalar (.i32 (active + 1))]) := by
  sorry

#print axioms correctness
end RundownProof
