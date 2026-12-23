module
public import Veil
public meta import TlaLinkLatch
public import TlaLinkLatch

set_option veil.smt.trust false
veil module Latch
individual status : String
individual failedOnce : Bool
#gen_state
after_init {
  status := TlaLinkLatch.initial
  failedOnce := false
}
action fail (won : Bool) {
  require TlaLinkLatch.tryFailEnabled status won = true
  status := TlaLinkLatch.tryFail status won
  failedOnce := failedOnce || won
}
/- @link {"bind":[{"id":"latch::try-set","source":{"symbol":"M:VeilKindExample.LatchClient.TrySet"}}]} -/
action set (won : Bool) {
  require TlaLinkLatch.trySetEnabled status won = true
  status := TlaLinkLatch.trySet status won
}
safety [failureStaysFailed] failedOnce → status = "failed"
termination false
#gen_spec
end Latch
