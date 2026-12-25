/-! Sequential rundown state transition shared by the compiled-method proof. -/
namespace RundownModel

/-- Successful completion consumes one existing admission. -/
def complete (active : Nat) : Nat := active - 1

end RundownModel
