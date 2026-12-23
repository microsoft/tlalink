module
public import Veil
public meta import TlaLinkRegister
public import TlaLinkRegister

set_option veil.smt.trust false
veil module RegisterOverwrite
individual cell : Option String
individual frozen : Bool
#gen_state
after_init {
  cell := TlaLinkRegister.initial
  frozen := false
}
action setFirst {
  require cell.isNone
  cell := TlaLinkRegister.set cell "alpha"
  frozen := true
}
/- @link {"bind":[{"id":"register::try-set","source":{"symbol":"M:VeilKindExample.RegisterClient.TrySet(System.String)"}}]} -/
action trySet (won : Bool) {
  require TlaLinkRegister.trySetEnabled cell won = true
  cell := TlaLinkRegister.set cell "beta"
}
safety [firstWritePersists] frozen → cell = some "alpha"
termination false
#gen_spec
end RegisterOverwrite
