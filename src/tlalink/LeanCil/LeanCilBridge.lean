/-! Checks the selected theorem's extracted entry and reports its native declaration and axioms. -/
open Lean in
run_cmd do
  let theoremName := "__THEOREM__".toName
  let .thmInfo info ← getConstInfo theoremName | throwError "Expected theorem {theoremName}"
  let some ranges ← findDeclarationRanges? theoremName | throwError "Missing theorem source range"
  let (head, method, extracted) ← Lean.Elab.Command.liftTermElabM do
    Lean.Meta.forallTelescope info.type fun _ body => do
      let check (body program : Expr) : Lean.Meta.MetaM (String × Nat × Bool) := do
        let body ← Lean.Meta.withTransparency .reducible <| Lean.Meta.whnf body
        let .const head _ := body.getAppFn | throwError "Expected a CIL contract conclusion"
        let arguments := body.getAppArgs
        let (programAt, methodAt) ←
          if head == `CIL.Safety.MethodContract.Holds then pure (3, 4)
          else if head == `CIL.Safety.Ensures ||
              head == `CIL.Safety.External.Ensures then pure (0, 1)
          else throwError "Unsupported CIL theorem conclusion {head}"
        unless methodAt < arguments.size do throwError "Missing extracted entry"
        unless ← Lean.Meta.isDefEq arguments[programAt]! program do
          throwError "Theorem is about a different program"
        unless ← Lean.Meta.isDefEq arguments[methodAt]! (mkNatLit 0) do
          throwError "Theorem is about a different entry"
        return (head.toString, 0, true)
      let body ← Lean.Meta.withTransparency .reducible <| Lean.Meta.whnf body
      if body.getAppFn == mkConst `CIL.Safety.HoldsGiven then
        let arguments := body.getAppArgs
        unless arguments.size == 3 do throwError "Invalid imported contract conclusion"
        unless ← Lean.Meta.isDefEq arguments[0]! (mkConst `Extracted.program) do
          throwError "Imported contract is about a different program"
        unless ← Lean.Meta.isDefEq arguments[1]! (mkConst `Extracted.ImportsHold) do
          throwError "Imported contract uses a different premise"
        Lean.Meta.lambdaTelescope arguments[2]! fun linked conclusion => do
          unless linked.size == 1 do throwError "Expected one linked program"
          let (_, method, extracted) ← check conclusion linked[0]!
          return ("CIL.Safety.HoldsGiven", method, extracted)
      else check body (mkConst `Extracted.program)
  let axioms ← Lean.collectAxioms theoremName
  let result := Json.mkObj [
    ("theorem", toJson theoremName.toString), ("head", toJson head),
    ("method", toJson method), ("extracted", toJson extracted),
    ("line", toJson ranges.range.pos.line), ("column", toJson ranges.range.charUtf16),
    ("axioms", toJson (axioms.map (·.toString)))]
  IO.FS.writeFile "__AUDIT__" result.compress
