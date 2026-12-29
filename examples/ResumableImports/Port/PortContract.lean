import CIL.Safety.MethodContract

/-! Ordinary contract of the separate fixture assembly, not a model of blocking or failure. -/
open CIL.Safety

def PortContract.call : MethodContract (CIL.W32 × CIL.W32) CIL.W32 where
  args input := [.scalar (.i32 input.1), .scalar (.i32 input.2)]
  results id := [.scalar (.i32 id)]
  pre _ memory := memory.WellFormed
  footprint _ := []
  post input _ _ id := id = input.2
