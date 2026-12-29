import Extracted
import CIL.Safety.ResumableImports
import TlaLinkCountingResource

/-! Two invocations of the extracted entry share one permit, not a CLR heap. -/
namespace Counting
open CIL.Safety.Resumable TlaLinkCountingResource

abbrev Resource := State Nat

def start (id : Nat) : Execution :=
  invoke Extracted.program Extracted.imports 32 0 [.scalar (.i32 (BitVec.ofNat 32 id))] .empty

def expect (operation id : Nat) (execution : Execution) : Option Request := do
  let .request call _ := execution | none
  guard (call.index == 0 && call.slot.identity ==
    "Port, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null::System.UInt32 Counting.Port::Call(System.UInt32,System.UInt32)")
  let [.scalar (.i32 op), .scalar (.i32 who)] := call.arguments | none
  guard (op.toNat == operation && who.toNat == id)
  return call

/-- Register a waiter once. Until granted, it keeps its original CIL continuation. -/
def register (s : Resource) (id : Nat) (execution : Execution) : Option Resource := do
  let _ ← expect 1 id execution
  guard (acquireEnabled s id)
  return acquire s id

def enter (s : Resource) (id : Nat) (execution : Execution) : Option (Resource × Execution) := do
  let _ ← expect 1 id execution
  guard (resumeEnabled s id && !s.closed)
  let reading ← advance? execution fun call => some (.returned call.memory [.scalar (.i32 0)])
  let _ ← expect 2 id reading
  return (TlaLinkCountingResource.resume s id, reading)

/-- Keep the read site so a fault elsewhere cannot count as the injected exception. -/
def read (id : Nat) (reading : Execution) (fails : Bool) : Option (Request × Execution) := do
  let site ← expect 2 id reading
  let after ← advance? reading fun call => some (if fails then
    .raised call.memory (.thrown .invalidOperation)
    else .returned call.memory [.scalar (.i32 42)])
  return (site, after)

def completed (site : Request) (fails : Bool) (execution : Execution) : Bool :=
  match execution with
  | .done (.ok (_, [.scalar (.i32 42)])) => !fails
  | .done (.error fault) =>
    fails && fault.location == ⟨site.caller, site.pc, .thrown .invalidOperation⟩
  | _ => false

/-- Only an observed release from the holder can change the shared permit state. -/
def finish (s : Resource) (id : Nat) (reading : Execution) (fails : Bool) :
    Option Resource := do
  let (site, cleanup) ← read id reading fails
  let _ ← expect 3 id cleanup
  guard (releaseEnabled s 1)
  let done ← advance? cleanup fun call => some (.returned call.memory [.scalar (.i32 0)])
  guard (completed site fails done)
  return release s

def contended : Option (Resource × Execution × Execution) := do
  let first := start 1
  let second := start 2
  let granted ← register (initial 1) 1 first
  let (held, reading) ← enter granted 1 first
  let waiting ← register held 2 second
  guard (waiting.available == 0 && waiting.queue == [2] && waiting.granted.isEmpty)
  guard ((enter waiting 2 second).isNone && !acquireEnabled waiting 2)
  return (waiting, reading, second)

def schedule (failFirst failSecond : Bool) : Option Resource := do
  let (waiting, reading, second) ← contended
  let handedOff ← finish waiting 1 reading failFirst
  guard (handedOff.available == 0 && handedOff.queue.isEmpty && handedOff.granted == [2])
  let (held, readingAgain) ← enter handedOff 2 second
  finish held 2 readingAgain failSecond

end Counting
#print axioms Extracted.translation_valid
