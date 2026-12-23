module
public import Veil
public meta import TlaLinkChannel
public import TlaLinkChannel

set_option veil.smt.trust false
veil module ChannelRetainAfterAbort
individual channel : TlaLinkChannel.State String
#gen_state
after_init {
  channel := TlaLinkChannel.initial
}
action enqueue {
  require channel.items.length < 2
  require TlaLinkChannel.tryEnqueueEnabled channel true = true
  channel := TlaLinkChannel.tryEnqueue channel "note" true
}
action dequeue {
  require TlaLinkChannel.dequeueEnabled channel "note" = true
  channel := TlaLinkChannel.dequeue channel
}
action waitForItem {
  require TlaLinkChannel.startWaitEnabled channel = true
  channel := TlaLinkChannel.startWait channel
}
/- @link {"bind":[{"id":"channel::abort","source":{"symbol":"M:VeilKindExample.ChannelClient.Abort"}}]} -/
action abort {
  require TlaLinkChannel.completeEnabled "abort" = true
  channel := { channel with completion := "abort", waiting := false }
}
safety [abortDiscardsPending] channel.completion = "abort" → channel.items.isEmpty
termination false
#gen_spec
end ChannelRetainAfterAbort
