import Extracted
import PortContract
import CIL.Safety.SymbolicExecution

/-! Publish a real checked static import rather than manufacturing a slot. -/
open CIL.Safety

theorem PortProof.correct : MethodContract.Holds PortContract.call Extracted.program 0 := by
  rintro ⟨operation, id⟩ memory _
  refine MethodContract.Holds.intro memory.enterActivation id ?_
    (Confined.enterActivation _ memory) rfl
  cil_checked_steps
#print axioms PortProof.correct
