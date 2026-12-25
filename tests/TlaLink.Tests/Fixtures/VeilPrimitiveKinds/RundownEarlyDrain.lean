module
public import Veil
public meta import TlaLinkRundownGate
public import TlaLinkRundownGate

set_option veil.smt.trust false
veil module RundownEarlyDrain
individual gate : TlaLinkRundownGate.State
individual failedObserved : Bool
#gen_state
after_init {
  gate := TlaLinkRundownGate.initial
  failedObserved := false
}
action enter (ok : Bool) {
  require gate.active < 2 ∧ TlaLinkRundownGate.tryEnterEnabled gate ok = true
  gate := TlaLinkRundownGate.tryEnter gate ok
}
action close {
  gate := { TlaLinkRundownGate.close gate with signaled := true }
}
action settle {
  require TlaLinkRundownGate.completeEnabled gate = true
  gate := TlaLinkRundownGate.completeSuccess gate
}
/- @link {"bind":[{"id":"rundown::fail","source":{"symbol":"M:VeilKindExample.RundownClient.Fail"}}]} -/
action fail {
  require TlaLinkRundownGate.completeEnabled gate = true
  gate := TlaLinkRundownGate.completeFailure gate
  failedObserved := true
}
safety [drainIsQuiescent]
  (gate.signaled → gate.closed ∧ gate.active = 0) ∧ gate.failed = failedObserved
termination false
#gen_spec
end RundownEarlyDrain
