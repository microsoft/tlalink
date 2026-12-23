module
public import Veil

@[expose] public section
namespace CounterStep

def enabled (level delta : Nat) : Bool := delta == 1 && level < 3

def next (level delta : Nat) : Nat := level + delta + 1

end CounterStep
