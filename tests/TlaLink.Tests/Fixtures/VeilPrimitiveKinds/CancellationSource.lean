module
public import Veil
public meta import TlaLinkCancellationSource
public import TlaLinkCancellationSource

set_option veil.smt.trust false
veil module CancellationSource
individual source : TlaLinkCancellationSource.State
individual atDispose : Bool
#gen_state
after_init {
  source := TlaLinkCancellationSource.initial
  atDispose := false
}
action dispose {
  atDispose := TlaLinkCancellationSource.viewRequested source
  source := TlaLinkCancellationSource.dispose source
}
/- @link {"bind":[{"id":"cancellation::cancel","source":{"symbol":"M:VeilKindExample.CancellationClient.Cancel"}}]} -/
action cancel {
  require TlaLinkCancellationSource.cancelEnabled source = true
  source := TlaLinkCancellationSource.cancel source
}
safety [noCancelAfterDispose] source.disposed → source.requested = atDispose
termination false
#gen_spec
end CancellationSource
