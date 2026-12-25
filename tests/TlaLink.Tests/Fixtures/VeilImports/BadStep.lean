module
public import Veil

@[expose] public section
namespace BadStep

axiom fabricated : Nat

def increment (value : Nat) : Nat := value + 1

end BadStep
