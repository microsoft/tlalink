module
public import Veil
public meta import Step
public import Step

set_option veil.smt.trust false
veil module HelperLamp
individual level : Nat
#gen_state
after_init { level := 0 }
/- @link {"bind":[{"id":"lamp::raise","source":{"symbol":"M:VeilExample.Lamp.Raise","syntax":"IfStatement","tokens":"if (Level \u003C 3) Level\u002B\u002B;"}}]} -/
action raiseLevel {
  require level < 3
  level := Step.increment level
}
action atLimit {
  require level = 3
}
safety [bounded] level ≤ 3
termination [full] level = 3
#gen_spec
prove_veil_invariant_goal raiseLevel bounded using wp by
  simp [Step.increment]
  omega
end HelperLamp
