#gen_executable

open Lean in
def tlalinkExportGraph {σ κ : Type} [Inhabited σ] [BEq σ] [ToJson σ] [ToJson κ]
    (initial : List σ) (successors : σ → List (κ × σ) × Bool)
    (projectViews : σ → Json) (limit : Nat) : IO Json := do
  let mut states : Array σ := #[]
  let mut initialIds : Array Nat := #[]
  for state in initial do
    let id := (states.toList.findIdx? (· == state)).getD states.size
    if id == states.size then states := states.push state
    initialIds := initialIds.push id
  let mut transitions : Array Json := #[]
  let mut views : Array Json := #[]
  let mut index := 0
  while index < states.size do
    if states.size > limit then throw (IO.userError "Veil graph exceeds the declared state limit")
    let state := states[index]!
    views := views.push (projectViews state)
    let (next, hasFailures) := successors state
    if hasFailures then throw (IO.userError "Veil trace does not support reachable assertion failures")
    for (label, post) in next do
      let id := (states.toList.findIdx? (· == post)).getD states.size
      if id == states.size then states := states.push post
      transitions := transitions.push <| Json.mkObj [
        ("from", toJson index), ("to", toJson id), ("label", toJson label)]
      if transitions.size > 1000000 then
        throw (IO.userError "Veil graph exceeds the supported transition limit")
    index := index + 1
  return Json.mkObj [
    ("initials", toJson initialIds), ("states", toJson (states.map toJson)),
    ("views", toJson views),
    ("transitions", toJson transitions)]

run_cmd do
  let m ← getCurrentModule (errMsg := "Expected one Veil module")
  let some executable ← Veil.getExecutableModule? m.name
    | throwError "Missing Veil executable transition system"
  let instName := Lean.mkIdent `inst
  let theoryName := Lean.mkIdent `th
  let sortArguments ← executable.instantiationFields.mapM fun field =>
    `($instName.$(Lean.mkIdent field))
  let instantiation ← `(term| __veil_instantiation% { TLALINK_PARAMETERS })
  let graph ← `(let $instName : $(Lean.mkIdent (m.name ++ `Instantiation)) := $instantiation
    let $theoryName : $(Lean.mkIdent (m.name ++ `Theory)) $sortArguments* := {}
    letI : Veil.LogSwitch := ⟨false⟩
    let system := $(Lean.mkIdent (m.name ++ `enumerableTransitionSystem)) $sortArguments* $theoryName
    tlalinkExportGraph system.initStates (fun state =>
      let transitions := system.tr $theoryName state
      (transitions.successes, !transitions.failures.isEmpty))
      (fun state => (TLALINK_VIEWS)) TLALINK_STATE_LIMIT)
  let result ← Lean.Elab.Command.liftTermElabM do
    let expression ← Lean.Elab.Term.elabTerm graph
      (some (Lean.mkApp (Lean.mkConst ``IO) (Lean.mkConst ``Lean.Json)))
    Veil.ModelChecker.Compilation.evalJsonComputation expression
  IO.FS.writeFile "graph.json" (← result).compress
