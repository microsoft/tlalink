module
public import Veil
public meta import TlaLinkRegister
public import TlaLinkRegister

set_option veil.smt.trust false
veil module RegisterNat
individual cell : Option Nat
individual frozen : Bool
#gen_state
after_init {
  cell := TlaLinkRegister.initial
  frozen := false
}
action setFirst {
  require cell.isNone
  cell := TlaLinkRegister.set cell 7
  frozen := true
}
/- @link {"bind":[{"id":"register-nat::try-set","source":{"symbol":"M:VeilKindExample.RegisterNatClient.TrySet(System.Int32)"}}]} -/
action trySet (won : Bool) {
  require TlaLinkRegister.trySetEnabled cell won = true
  cell := TlaLinkRegister.trySet cell 11 won
}
safety [firstWritePersists] frozen → cell = some 7
termination false
#gen_spec
end RegisterNat
