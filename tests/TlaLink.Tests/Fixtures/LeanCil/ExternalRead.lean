import Extracted
import CIL.Safety.ExternalExecution

/-! Conditional normal execution with an explicit consumer-owned volatile read. -/
namespace ExternalProof
open CIL.Safety CIL.Safety.External

/-- This interpretation reads only the checked reference supplied by the compiled caller. -/
def reads : Handler Unit := Handler.ofValues fun _ arguments memory world =>
  match arguments with
  | [.reference reference] =>
    match loadValue memory reference 4 true with
    | .ok value => .returned memory world [.scalar value]
    | .error fault => .raised memory world fault none
  | _ => .raised memory world .invalidState none

/- @link {"bind":[{"id":"external::read","source":{
  "symbol":"M:LeanCilExample.ExternalCounter.Read(System.Int32)"
}}]} -/
theorem correctness :
    External.Ensures Extracted.program 0 Unit reads [.scalar (.i32 7)] Memory.empty ()
      (fun _ _ values => values = [.scalar (.i32 7)]) := by
  let outcome := run Extracted.program reads 32
    (enter Extracted.program 0 [.scalar (.i32 7)] Memory.empty ())
  refine ⟨32, outcome.state.memory, (), [.scalar (.i32 7)], ?_, ?_⟩
  · rfl
  · rfl
#print axioms correctness
end ExternalProof
