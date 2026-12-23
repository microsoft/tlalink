module
public import Veil

@[expose] public section
namespace TlaLinkCancellationSource

@[veil_decl] structure State where
  requested : Bool
  disposed : Bool
deriving BEq, Inhabited, Repr

def initial : State := ⟨false, false⟩

def cancelEnabled (s : State) : Bool := !s.disposed

def cancelRejected (s : State) : Bool := s.disposed

def cancel (s : State) : State := { s with requested := true }

def dispose (s : State) : State := { s with disposed := true }

def canWait (s : State) : Bool := s.requested

def viewRequested (s : State) : Bool := s.requested

def viewDisposed (s : State) : Bool := s.disposed

end TlaLinkCancellationSource
