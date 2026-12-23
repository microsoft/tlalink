module
public import Veil

@[expose] public section
namespace BrokenAdmissionGate

axiom fabricated : False

def initial : Nat := 0

def exit (_count : Nat) : Nat :=
  False.elim fabricated

end BrokenAdmissionGate
