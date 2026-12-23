module
public import Veil

set_option veil.smt.trust false
veil module Lamp
individual level : Nat
#gen_state
after_init {
  level := 0
}

/- @link {"bind":[{"id":"lamp::raise","source":{"symbol":"M:VeilExample.Lamp.Raise","syntax":"IfStatement","tokens":"if (Level \u003C 3) Level\u002B\u002B;","match":1,"expected_matches":1}}]} -/
action raiseLevel {
  require level < 3
  level := level + 1
}

action atLimit {
  require level = 3
}
safety [bounded] level ≤ 3
termination [full] level = 3
temporal [fills] ◇ ⌜ level = 3 ⌝
temporal [advances] □ (⌜ level < 3 ⌝ → ◯ ⌜ level > 0 ⌝)
#gen_spec
prove_temporal_by [advances]
  tclear hInit hInv
  tmonotone
  unveil_temporal
  grind
end Lamp
