module
public import Veil

@[expose] public section
namespace TlaLinkChannel

@[veil_decl] structure State (α : Type) where
  items : List α
  completion : String
  waiting : Bool
deriving BEq, Inhabited, Repr

def initial {α : Type} : State α := ⟨[], "open", false⟩

def tryEnqueueEnabled {α : Type} (s : State α) (ok : Bool) : Bool :=
  ok == (s.completion == "open")

def tryEnqueue {α : Type} (s : State α) (item : α) (ok : Bool) : State α :=
  if ok then { s with items := s.items ++ [item], waiting := false } else s

def dequeueEnabled {α : Type} [BEq α] (s : State α) (item : α) : Bool :=
  s.items.head? == some item

def dequeue {α : Type} (s : State α) : State α :=
  { s with items := s.items.drop 1 }

def startWaitEnabled {α : Type} (s : State α) : Bool :=
  s.items.isEmpty && s.completion == "open" && !s.waiting

def startWait {α : Type} (s : State α) : State α :=
  { s with waiting := true }

def completeEnabled (mode : String) : Bool :=
  mode == "drain" || mode == "abort"

def completeChanges {α : Type} (s : State α) (mode : String) : Bool :=
  s.completion == "open" || (s.completion == "drain" && mode == "abort")

def complete {α : Type} (s : State α) (mode : String) : State α :=
  if completeChanges s mode then
    { s with completion := mode, items := if mode == "abort" then [] else s.items, waiting := false }
  else s

def canDequeue {α : Type} (s : State α) : Bool :=
  !s.items.isEmpty || s.completion != "open"

def viewItems {α : Type} (s : State α) : Nat := s.items.length

def viewCompletion {α : Type} (s : State α) : String := s.completion

def viewWaiting {α : Type} (s : State α) : Bool := s.waiting

end TlaLinkChannel
