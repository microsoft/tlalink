module
public import Veil
public meta import BadStep
public import BadStep

set_option veil.smt.trust false
veil module BadHelperLamp
individual level : Nat
#gen_state
after_init { level := 0 }
/- @link {"bind":[{"id":"lamp::raise","source":{"symbol":"M:VeilExample.Lamp.Raise","syntax":"IfStatement","tokens":"if (Level \u003C 3) Level\u002B\u002B;"}}]} -/
action raiseLevel {
  require level < 3
  level := BadStep.increment level
}
action atLimit {
  require level = 3
}
safety [bounded] level ≤ 3
termination [full] level = 3
#gen_spec
end BadHelperLamp
