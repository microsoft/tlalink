module
public import Veil

@[expose] public section
namespace TlaLinkRegister

def initial {α : Type} : Option α := none

def set {α : Type} (_current : Option α) (value : α) : Option α :=
  some value

def trySetEnabled {α : Type} (current : Option α) (won : Bool) : Bool :=
  won == current.isNone

def trySet {α : Type} (current : Option α) (value : α) (won : Bool) : Option α :=
  if won then some value else current

def view {α : Type} (current : Option α) : Option α := current

end TlaLinkRegister
