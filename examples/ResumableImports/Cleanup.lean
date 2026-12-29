import Scenario

/-! Both reads independently succeed or raise. No other completion is accepted. -/
namespace Counting

theorem releaseOnBothPaths (failFirst failSecond : Bool) :
    schedule failFirst failSecond = some (TlaLinkCountingResource.initial 1) := by
  cases failFirst <;> cases failSecond <;> cil_kernel_rfl
#print axioms releaseOnBothPaths

end Counting
