module
public import Veil

set_option veil.smt.trust false
veil module CleanLifetime
individual phase : Nat
#gen_state
after_init {
  phase := 0
}
/- @link {"bind":[{"id":"clean::dispose","source":{"symbol":"M:VeilTraceSample.CleanLifetimeHost.Main(System.String[])","syntax":"UsingStatement"}}],"capture":[{"binding":"clean::dispose","actor":"1","operation":"1","point":"cleanup","classification":"transition"}]} -/
action dispose {
  require phase = 0
  phase := 1
}
/- @link {"bind":[{"id":"clean::abort","source":{"symbol":"M:VeilTraceSample.CleanLifetimeHost.Main(System.String[])","syntax":"LocalDeclarationStatement","tokens":"bool aborted = resource.AbortPending();"}}],"capture":[{"binding":"clean::abort","actor":"1","operation":"1","point":"commit","classification":"transition","arguments":["aborted"]}]} -/
action abort (ok : Bool) {
  require phase = 1
  require ok = true
  phase := 2
}
safety [bounded] phase ≤ 2
#gen_spec
end CleanLifetime
