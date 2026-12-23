module
public import Veil
public meta import TlaLinkAdmissionGate
public import TlaLinkAdmissionGate

set_option veil.smt.trust false
veil module GateIndexedWrong
/- @link {"instance":[{"id":"gate::instance","field":"F:VeilPrimitiveExample.GateClient.gate","kind_instance":"TlaLinkAdmissionGate","model":"gates","index":["i"]}]} -/
function gates : Fin 2 → TlaLinkAdmissionGate.State
#gen_state
after_init { gates I := TlaLinkAdmissionGate.initial }
/- @link {"bind":[{"id":"gate::enter","source":{"symbol":"M:VeilPrimitiveExample.GateClient.TryEnter","syntax":"LocalDeclarationStatement","tokens":"bool accepted = this.gate.TryEnter();"}}]} -/
action tryEnter (i : Fin 2) (ok : Bool) {
  require TlaLinkAdmissionGate.tryEnterEnabled (gates i) 2 ok = true
  gates 0 := TlaLinkAdmissionGate.tryEnter (gates 0) ok
}
/- @link {"bind":[{"id":"gate::exit","source":{"symbol":"M:VeilPrimitiveExample.GateClient.Exit","syntax":"ExpressionStatement","tokens":"this.gate.Exit();"}}]} -/
action exit (i : Fin 2) {
  require TlaLinkAdmissionGate.exitEnabled (gates i) = true
  gates i := TlaLinkAdmissionGate.exit (gates i)
}
/- @link {"bind":[{"id":"gate::close","source":{"symbol":"M:VeilPrimitiveExample.GateClient.Close","syntax":"ExpressionStatement","tokens":"this.gate.Close();"}}]} -/
action close (i : Fin 2) {
  gates i := TlaLinkAdmissionGate.close (gates i)
}
safety [bounded] ∀ i, (gates i).count ≤ 2
termination [finished] ∀ i, (gates i).closed ∧ (gates i).count = 0
#gen_spec
end GateIndexedWrong
