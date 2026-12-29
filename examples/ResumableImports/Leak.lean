import Scenario

/-! Distinguish the lost release from an unrelated rejection of the mutated assembly. -/
namespace Counting

def stranded (fails : Bool) : Option Bool := do
  let (waiting, reading, second) ← contended
  let (site, after) ← read 1 reading fails
  return completed site fails after && waiting.available == 0 &&
    waiting.queue == [2] && (enter waiting 2 second).isNone

theorem missingReleaseStrandsWaiter (fails : Bool) : stranded fails = some true := by
  cases fails <;> cil_kernel_rfl
#print axioms missingReleaseStrandsWaiter

theorem handoffFails (failFirst failSecond : Bool) : schedule failFirst failSecond = none := by
  cases failFirst <;> cases failSecond <;> cil_kernel_rfl
#print axioms handoffFails

end Counting
