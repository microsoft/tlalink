module
public import Veil

@[expose] public section
namespace TlaLinkRundownGate

@[veil_decl] structure State where
  active : Nat
  closed : Bool
  signaled : Bool
  failed : Bool
deriving BEq, Inhabited, Repr

def initial : State := ⟨0, false, false, false⟩

def tryEnterEnabled (s : State) (ok : Bool) : Bool := ok == !s.closed

def tryEnter (s : State) (ok : Bool) : State :=
  if ok then { s with active := s.active + 1 } else s

def completeEnabled (s : State) : Bool := s.active > 0

def completeSuccess (s : State) : State :=
  { s with active := s.active - 1, signaled := s.closed && s.active == 1 }

def completeFailure (s : State) : State :=
  { s with active := s.active - 1, signaled := s.closed && s.active == 1, failed := true }

def close (s : State) : State :=
  { s with closed := true, signaled := s.active == 0 }

def canWaitDrained (s : State) : Bool := s.signaled

def hasFailure (s : State) : Bool := s.failed

def viewActive (s : State) : Nat := s.active

def viewClosed (s : State) : Bool := s.closed

def viewSignaled (s : State) : Bool := s.signaled

def viewFailed (s : State) : Bool := s.failed

end TlaLinkRundownGate
