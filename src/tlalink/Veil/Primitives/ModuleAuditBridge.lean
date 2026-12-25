open Lean in
run_cmd do
  let env ← getEnv
  let modules : List String := TLALINK_AUDIT_MODULES
  let mut entries := #[]
  for moduleName in modules do
    let some moduleIndex := env.getModuleIdx? (Name.mkSimple moduleName)
      | throwError "Selected Veil module was not imported: {moduleName}"
    let constants := env.constants.fold (init := #[]) (fun names name _ =>
      if env.getModuleIdxFor? name == some moduleIndex then names.push name else names)
    let mut declarations := #[]
    for name in constants do
      let info ← getConstInfo name
      if info.isUnsafe then
        throwError "Imported Veil module {moduleName} has an unsafe declaration: {name}"
      let axioms ← collectAxioms name
      if axioms.any (fun ax => ax.toString != "propext" &&
          ax.toString != "Classical.choice" && ax.toString != "Quot.sound") then
        throwError "Imported Veil module {moduleName} depends on an unexpected axiom: {name}"
      declarations := declarations.push (Json.mkObj [
        ("name", toJson name.toString),
        ("axioms", toJson (axioms.map (·.toString)))])
    entries := entries.push (Json.mkObj [
      ("module", toJson moduleName), ("declarations", toJson declarations)])
  IO.FS.writeFile "module-audit.json" (toJson entries).compress
