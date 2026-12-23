module
public import Veil

set_option veil.smt.trust false
veil module FaultLifetime
individual phase : Nat
#gen_state
after_init {
  phase := 0
}
/- @link {"bind":[{"id":"fault::throw","source":{"symbol":"M:VeilTraceSample.FaultLifetimeHost.Main(System.String[])","syntax":"ExpressionStatement","tokens":"resource.Fail();"}}],"capture":[{"binding":"fault::throw","actor":"1","operation":"1","point":"fault","classification":"transition"}]} -/
action fail {
  require phase = 0
  phase := 1
}
/- @link {"bind":[{"id":"fault::dispose","source":{"symbol":"M:VeilTraceSample.FaultLifetimeHost.Main(System.String[])","syntax":"UsingStatement"}}],"capture":[{"binding":"fault::dispose","actor":"1","operation":"1","point":"cleanup","classification":"transition"}]} -/
action dispose {
  require phase = 1
  phase := 2
}
/- @link {"bind":[{"id":"fault::late","source":{"symbol":"M:VeilTraceSample.FaultLifetimeHost.Main(System.String[])","syntax":"ExpressionStatement","tokens":"resource.LateConsume();"}}],"capture":[{"binding":"fault::late","actor":"1","operation":"1","point":"fault","classification":"transition"}]} -/
action late {
  require phase = 2
  phase := 3
}
safety [bounded] phase ≤ 3
#gen_spec
end FaultLifetime
