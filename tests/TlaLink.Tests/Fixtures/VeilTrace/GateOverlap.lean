module
public import Veil
public meta import TlaLinkAdmissionGate
public import TlaLinkAdmissionGate

set_option veil.smt.trust false
veil module GateOverlap
/- @link {"instance":[{"id":"gate::instance","field":"F:VeilPrimitiveExample.GateClient.gate","kind_instance":"TlaLinkAdmissionGate","model":"gate"}]} -/
individual gate : TlaLinkAdmissionGate.State
#gen_state
after_init {
  gate := TlaLinkAdmissionGate.initial
}
/- @link {"bind":[{"id":"gate::enter","source":{"symbol":"M:VeilPrimitiveExample.GateClient.TryEnter","syntax":"LocalDeclarationStatement","tokens":"bool accepted = this.gate.TryEnter();"}}],"capture":[{"binding":"gate::enter","actor":"1","operation":"$call","point":"commit","classification":"transition","arguments":["accepted"]}]} -/
action tryEnter (ok : Bool) {
  require TlaLinkAdmissionGate.tryEnterEnabled gate 2 ok = true
  gate := TlaLinkAdmissionGate.tryEnter gate ok
}
/- @link {"bind":[{"id":"gate::exit","source":{"symbol":"M:VeilPrimitiveExample.GateClient.Exit","syntax":"ExpressionStatement","tokens":"this.gate.Exit();"}}],"capture":[{"binding":"gate::exit","actor":"1","operation":"$call","point":"commit","classification":"transition"}]} -/
action exit {
  require TlaLinkAdmissionGate.exitEnabled gate = true
  gate := TlaLinkAdmissionGate.exit gate
}
/- @link {"bind":[{"id":"gate::close","source":{"symbol":"M:VeilPrimitiveExample.GateClient.Close","syntax":"ExpressionStatement","tokens":"this.gate.Close();"}}],"capture":[{"binding":"gate::close","actor":"1","operation":"$call","point":"commit","classification":"transition"}]} -/
action close {
  gate := TlaLinkAdmissionGate.close gate
}
safety [bounded] gate.count ≤ 2
safety [drainSignal] gate.signaled → gate.closed ∧ gate.count = 0
#gen_spec
end GateOverlap
