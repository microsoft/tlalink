module
public import Veil
public meta import TlaLinkOnce
public import TlaLinkOnce

set_option veil.smt.trust false
veil module Once
individual status : String
individual published : Bool
#gen_state
after_init {
  status := TlaLinkOnce.initial
  published := false
}
action publish (won : Bool) {
  require TlaLinkOnce.publishEnabled status won = true
  status := TlaLinkOnce.publish status won
  published := published || won
}
/- @link {"bind":[{"id":"once::start","source":{"symbol":"M:VeilKindExample.OnceClient.Start"}}]} -/
action start {
  require TlaLinkOnce.startEnabled status = true
  status := TlaLinkOnce.start status
}
action settle {
  require TlaLinkOnce.settleEnabled status = true
  status := TlaLinkOnce.settle status
}
safety [workNeedsPublication] (status = "running" ∨ status = "settled") → published
termination false
#gen_spec
end Once
