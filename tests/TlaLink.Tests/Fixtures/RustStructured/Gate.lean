module
public import Veil

set_option veil.smt.trust false
veil module RustGate
/- @link {"bind":[{"id":"gate::active","reason":"Lock-consistent Rust state observation"}],"capture":[{"binding":"gate::active","guard":"state","type":"bool"}]} -/
individual active : Bool
individual closed : Bool
#gen_state
after_init {
  active := false
  closed := false
}

/- @link {"bind":[{"id":"gate::acquire","reason":"Rust acquire after guarded state publication"}],"capture":[{"binding":"gate::acquire","actor":"1","operation":"1","arguments":["credit"],"argument_types":["int"],"point":"commit","classification":"transition","observe":["gate::active"]}]} -/
action acquire (credit : Fin 2) {
  require credit = 1
  require ¬ active ∧ ¬ closed
  active := true
}

/- @link {"bind":[{"id":"gate::release","reason":"Successful structured Drop releases the guarded state"}],"capture":[{"binding":"gate::release","actor":"1","operation":"1","point":"cleanup","classification":"transition","observe":["gate::active"]}]} -/
action release {
  require active
  active := false
}

/- @link {"bind":[{"id":"gate::close","reason":"Completed close must follow release"}],"capture":[{"binding":"gate::close","actor":"1","operation":"1","point":"complete","classification":"transition","observe":["gate::active"]}]} -/
action closeGate {
  require ¬ active ∧ ¬ closed
  closed := true
}
safety [closed_is_empty] closed → ¬ active
#gen_spec
end RustGate
