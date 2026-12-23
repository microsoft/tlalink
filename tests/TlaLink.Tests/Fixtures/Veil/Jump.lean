module
public import Veil
veil module Lamp
individual level : Nat
#gen_state
after_init { level := 0 }
/- @link {"bind":[{"id":"lamp::raise","source":{"symbol":"M:VeilExample.Lamp.Raise","syntax":"IfStatement","tokens":"if (Level < 3) Level++;"}}]} -/
action raiseLevel (jump : Bool) {
  require level < 3
  if jump then level := 4
  else level := level + 1
}
safety [bounded] level ≤ 3
termination [full] level = 3
#gen_spec
end Lamp
