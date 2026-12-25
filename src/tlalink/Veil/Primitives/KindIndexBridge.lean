open Lean in
run_cmd do
  let some kind ← IO.getEnv "TLALINK_KIND_MODULE"
    | throwError "Missing selected Veil primitive kind module"
  let some raw ← IO.getEnv "TLALINK_KIND_OPERATORS"
    | throwError "Missing selected Veil primitive operators"
  let operators ← match Json.parse raw with
    | .error reason => throwError "Invalid Veil primitive operator selection: {reason}"
    | .ok json => match fromJson? json with
      | .error reason => throwError "Invalid Veil primitive operator selection: {reason}"
      | .ok (names : List String) => pure names
  let env ← getEnv
  let mut result := #[]
  for operator in operators do
    let name := Name.mkStr1 kind ++ Name.mkSimple operator
    let info ← getConstInfo name
    if info.isUnsafe then
      throwError "Veil primitive operator is unsafe: {name}"
    let some value := info.value? (allowOpaque := true)
      | throwError "Veil primitive operator is not a definition: {name}"
    let statement ← Lean.Elab.Command.liftTermElabM do
      return (← Lean.Meta.ppExpr info.type).pretty
    let axioms ← collectAxioms name
    result := result.push (Json.mkObj [
      ("name", toJson name.toString),
      ("type", toJson statement),
      ("references", toJson (value.getUsedConstants.map (·.toString))),
      ("axioms", toJson (axioms.map (·.toString)))])
  let imports := env.imports.map (·.module.toString)
  let closure := env.allImportedModuleNames.map (·.toString)
  IO.FS.writeFile "kind-index.json" (Json.mkObj [
    ("kind", toJson kind),
    ("operators", toJson result),
    ("imports", toJson imports),
    ("closure", toJson closure)]).compress
