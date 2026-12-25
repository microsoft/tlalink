module
public import Veil
public meta import TlaLinkCountingResource
public import TlaLinkCountingResource

set_option veil.smt.trust false
veil module CountingDoubleCredit
individual resource : TlaLinkCountingResource.State String
#gen_state
after_init {
  resource := TlaLinkCountingResource.initial 2
}
action acquire (ok : Bool) {
  require TlaLinkCountingResource.tryAcquireEnabled resource ok = true
  resource := TlaLinkCountingResource.tryAcquire resource ok
}
action queueWaiter {
  require TlaLinkCountingResource.acquireEnabled resource "waiter" = true
  resource := TlaLinkCountingResource.acquire resource "waiter"
}
/- @link {"bind":[{"id":"counting::release","source":{"symbol":"M:VeilKindExample.CountingClient.Release"}}]} -/
action release {
  require TlaLinkCountingResource.releaseEnabled resource 2 = true
  resource := { TlaLinkCountingResource.release resource with available := resource.available + 2 }
}
action resume {
  require TlaLinkCountingResource.resumeEnabled resource "waiter" = true
  resource := TlaLinkCountingResource.resume resource "waiter"
}
safety [boundedCredits] resource.available + resource.granted.length ≤ 2
termination false
#gen_spec
end CountingDoubleCredit
