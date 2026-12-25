open Lean Veil in
run_cmd do
  let m ← getCurrentModule (errMsg := "Expected one Veil module")
  let mut decls := #[]
  let span (kind : String) (n : Name) (s : Syntax) (parameters : Array String := #[]) : Lean.Elab.Command.CommandElabM Json := do
    let some r := s.getRange? | throwError "missing authored range for {n}"
    return Json.mkObj [("name", toJson n.toString), ("kind", toJson kind),
      ("start", toJson r.start.byteIdx), ("end", toJson r.stop.byteIdx),
      ("parameters", toJson parameters)]
  for f in m.signature do
    decls := decls.push (← span "state" f.name f.userSyntax)
  for a in m.procedures do
    let k := match a.info with
      | .initializer => "initializer"
      | .action .. => "action"
      | .procedure .. => "procedure"
    decls := decls.push (← span k a.name a.userSyntax (a.params.map (·.name.toString)))
  for p in m.assertions do
    let k := match p.kind with
      | .safety => "safety"
      | .invariant => "invariant"
      | .assumption => "assumption"
      | .trustedInvariant => "trusted"
      | .termination => "termination"
      | .stateConstraint => "state_constraint"
    decls := decls.push (← span k p.name p.userSyntax)
  for p in m.temporalProperties do
    decls := decls.push (← span "temporal" p.name p.userSyntax)
  let mut proofs := #[]
  let mode ← IO.getEnv "TLALINK_MODE"
  if mode == some "inductive" || mode == some "temporal-proof" then
    for a in m.procedures do
      if let .procedure .. := a.info then continue
      for p in (m.checkableInvariants.map (·.name)).push `doesNotThrow do
        let vc ← m.mkInvariantGoalVC (mkIdent a.name) (mkIdent p) .wp
        let n := m.name ++ vc.name
        let .thmInfo info ← withoutExporting <| getConstInfo n
          | throwError "missing theorem {n}"
        let axioms ← Lean.collectAxioms n
        let statement ← Lean.Elab.Command.liftTermElabM do
          let expected ← vc.toVCStatement.type
          unless ← Lean.Meta.isDefEq info.type expected do throwError "wrong theorem {n}"
          return (← Lean.Meta.ppExpr info.type).pretty
        proofs := proofs.push (Json.mkObj [("name", toJson n.toString),
          ("statement", toJson statement), ("axioms", toJson (axioms.map (·.toString)))])
  if mode == some "temporal-proof" then
    let some prop ← IO.getEnv "TLALINK_PROPERTY" | throwError "missing property"
    let id := mkIdent (Name.mkSimple prop)
    let n := m.name ++ id.getId ++ `_proof
    let .thmInfo info ← withoutExporting <| getConstInfo n | throwError "missing theorem {n}"
    let statement ← Lean.Elab.Command.liftTermElabM do
      let expected ← Lean.Elab.Term.elabType (← `(temporal_theorem_body_of% $id))
      unless ← Lean.Meta.isDefEq info.type expected do throwError "wrong temporal theorem {n}"
      return (← Lean.Meta.ppExpr info.type).pretty
    let axioms ← Lean.collectAxioms n
    proofs := proofs.push (Json.mkObj [("name", toJson n.toString),
      ("statement", toJson statement), ("axioms", toJson (axioms.map (·.toString)))])
  if mode == some "model-check" || mode == some "temporal-check" then
    if ← Lean.MonadLog.hasErrors then throwError "Veil checker elaboration failed"
    unless (← Veil.ModelChecker.Concrete.nextInstanceId.get) == 1 do
      throwError "expected exactly one TlaLink checker invocation"
    repeat
      if let some j ← Veil.ModelChecker.Concrete.getResultJson 0 then
        IO.FS.writeFile "search.json" j.compress
        break
      IO.sleep 10
  let imports := (← getEnv).imports.map (·.module.toString)
  let result := Json.mkObj [("module", toJson m.name.toString), ("imports", toJson imports),
    ("declarations", toJson decls),
    ("proofs", toJson proofs)]
  IO.FS.writeFile "native.json" result.compress
