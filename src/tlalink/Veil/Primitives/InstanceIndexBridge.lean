open Lean in
run_cmd do
  let m ← getCurrentModule (errMsg := "Expected an authored Veil module")
  let mut states := #[]
  for f in m.signature do
    let typeSyntax ← f.typeStx
    let (fieldType, arity, resultType) ← Lean.Elab.Command.liftTermElabM do
      let value ← Lean.Elab.Term.elabType typeSyntax
      let full := (← Lean.Meta.ppExpr value).pretty
      let (count, result) ← Lean.Meta.forallTelescope value fun arguments body => do
        return (arguments.size, (← Lean.Meta.ppExpr body).pretty)
      return (full, count, result)
    states := states.push (Json.mkObj [
      ("name", toJson f.name.toString), ("type", toJson fieldType),
      ("index_arity", toJson arity), ("result_type", toJson resultType)])
  let mut procedures := #[]
  for proc in m.procedures do
    let info ← getConstInfo (m.name ++ proc.name)
    let some body := info.value? (allowOpaque := true)
      | throwError "Veil action has no inspectable native body: {proc.name}"
    let mut pending := body.getUsedConstants.toList
    let mut seen : NameHashSet := {}
    let mut references := #[]
    while !pending.isEmpty do
      let name := pending.head!
      pending := pending.tail!
      if !seen.contains name then
        seen := seen.insert name
        references := references.push name.toString
        if m.procedures.any (fun other => m.name ++ other.name == name) then
          let called ← getConstInfo name
          if let some value := called.value? (allowOpaque := true) then
            pending := value.getUsedConstants.toList ++ pending
    procedures := procedures.push (Json.mkObj [
      ("name", toJson proc.name.toString),
      ("references", toJson references)])
  IO.FS.writeFile "primitive-native.json" (Json.mkObj [
    ("module", toJson m.name.toString),
    ("states", toJson states),
    ("actions", toJson procedures),
    ("imports", toJson ((← getEnv).imports.map (·.module.toString)))]).compress
