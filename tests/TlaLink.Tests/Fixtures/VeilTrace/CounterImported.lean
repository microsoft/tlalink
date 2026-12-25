module
public import Veil
public meta import CounterStep
public import CounterStep

set_option veil.smt.trust false
veil module Counter
/- @link {"bind":[{"id":"counter::level","source":{"symbol":"F:VeilTraceSample.Counter.level"}}],"capture":[{"binding":"counter::level","guard":"this.gate","type":"int"}]} -/
individual level : Nat
#gen_state
after_init {
  level := 0
}
/- @link {"bind":[{"id":"counter::raise","source":{"symbol":"M:VeilTraceSample.Counter.Raise(System.Int32)","syntax":"ExpressionStatement","tokens":"level += delta;"}}],"capture":[{"binding":"counter::raise","actor":"1","operation":"1","point":"commit","classification":"transition","arguments":["delta"],"observe":["counter::level"]}]} -/
action raiseLevel (delta : Fin 2) {
  require CounterStep.enabled level delta.val = true
  level := CounterStep.next level delta.val
}
safety [bounded] level ≤ 3
#gen_spec
end Counter
