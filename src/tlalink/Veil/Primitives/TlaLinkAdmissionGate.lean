module
public import Veil

@[expose] public section
namespace TlaLinkAdmissionGate

@[veil_decl] structure State where
  count : Nat
  closed : Bool
  signaled : Bool
deriving BEq, Inhabited, Repr

def initial : State := ⟨0, false, false⟩

def enterEnabled (s : State) : Bool := !s.closed

def enterRejected (s : State) : Bool := s.closed

def enter (s : State) : State := { s with count := s.count + 1 }

def tryEnterEnabled (s : State) (limit : Nat) (ok : Bool) : Bool :=
  ok == (!s.closed && s.count < limit)

def tryEnter (s : State) (ok : Bool) : State :=
  if ok then enter s else s

def exitEnabled (s : State) : Bool := s.count > 0

def exit (s : State) : State :=
  { s with count := s.count - 1, signaled := s.closed && s.count == 1 }

def close (s : State) : State :=
  { s with closed := true, signaled := s.count == 0 }

def canWaitDrained (s : State) : Bool := s.signaled

def viewCount (s : State) : Nat := s.count

def viewClosed (s : State) : Bool := s.closed

def viewSignaled (s : State) : Bool := s.signaled

end TlaLinkAdmissionGate
