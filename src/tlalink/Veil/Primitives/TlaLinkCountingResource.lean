module
public import Veil

@[expose] public section
namespace TlaLinkCountingResource

@[veil_decl] structure State (α : Type) where
  available : Nat
  queue : List α
  granted : List α
  closed : Bool
deriving BEq, Inhabited, Repr

def initial {α : Type} (capacity : Nat) : State α := ⟨capacity, [], [], false⟩

def free {α : Type} (s : State α) : Bool :=
  !s.closed && s.available > 0 && s.queue.isEmpty

def tryAcquireEnabled {α : Type} (s : State α) (ok : Bool) : Bool :=
  ok == free s

def tryAcquire {α : Type} (s : State α) (ok : Bool) : State α :=
  if ok then { s with available := s.available - 1 } else s

def acquireEnabled {α : Type} [BEq α] (s : State α) (waiter : α) : Bool :=
  !s.queue.contains waiter && !s.granted.contains waiter

def acquire {α : Type} (s : State α) (waiter : α) : State α :=
  if free s then
    { s with available := s.available - 1, granted := s.granted ++ [waiter] }
  else { s with queue := s.queue ++ [waiter] }

def releaseEnabled {α : Type} (s : State α) (capacity : Nat) : Bool :=
  s.available + s.granted.length < capacity

def release {α : Type} (s : State α) : State α :=
  if !s.closed && !s.queue.isEmpty then
    { s with queue := s.queue.drop 1, granted := s.granted ++ s.queue.take 1 }
  else { s with available := s.available + 1 }

def resumeEnabled {α : Type} [BEq α] (s : State α) (waiter : α) : Bool :=
  s.granted.contains waiter || (s.closed && s.queue.contains waiter)

def resume {α : Type} [BEq α] (s : State α) (waiter : α) : State α :=
  { s with queue := s.queue.filter (· != waiter), granted := s.granted.filter (· != waiter) }

def close {α : Type} (s : State α) : State α := { s with closed := true }

def canResume {α : Type} [BEq α] (s : State α) (waiter : α) : Bool :=
  resumeEnabled s waiter

def viewAvailable {α : Type} (s : State α) : Nat := s.available

def viewWaiting {α : Type} (s : State α) : Nat :=
  if s.closed then 0 else s.queue.length

def viewGranted {α : Type} (s : State α) : Nat := s.granted.length

def viewClosed {α : Type} (s : State α) : Bool := s.closed

end TlaLinkCountingResource
