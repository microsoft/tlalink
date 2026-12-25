module
public import Veil

set_option veil.smt.trust false
veil module Lamp
individual level : Nat
#gen_state
after_init {
  level := 0
}

/- @link {"bind":[{"id":"lamp::raise","source":{"symbol":"M:VeilExample.Lamp.Raise","syntax":"IfStatement","tokens":"if (Level <= 3) Level++;"}}]} -/
action raiseLevel {
  require level ≤ 3
  level := level + 1
}

safety [bounded] level ≤ 3
#gen_spec
end Lamp
