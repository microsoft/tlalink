module
public import Veil

set_option veil.smt.trust false
veil module Gate

individual occupied : Bool
individual closed : Bool
#gen_state

after_init {
  occupied := false
  closed := false
}

/- @link {"bind":[{"id":"gate::enter","source":{"symbol":"M:VeilExample.Gate.Enter","syntax":"LockStatement","tokens":"lock (sync) { if (closed || occupied) return false; occupied = true; return true; }","match":1,"expected_matches":1}}]} -/
action enter {
  require ¬ closed ∧ ¬ occupied
  occupied := true
}

/- @link {"bind":[{"id":"gate::leave","source":{"symbol":"M:VeilExample.Gate.Leave","syntax":"LockStatement","tokens":"lock (sync) occupied = false;","match":1,"expected_matches":1}}]} -/
action leave {
  occupied := false
}

/- @link {"bind":[{"id":"gate::close","source":{"symbol":"M:VeilExample.Gate.Close","syntax":"LockStatement","tokens":"lock (sync) { if (occupied) return false; closed = true; return true; }","match":1,"expected_matches":1}}]} -/
action closeGate {
  require ¬ occupied
  closed := true
}

safety [closed_is_empty] closed → ¬ occupied
#gen_spec
end Gate
