---------------- MODULE Lifecycle ----------------
VARIABLE active, finished
vars == <<active, finished>>
Init == active = FALSE /\ finished = FALSE

(* @link {"bind":[{"id":"lifecycle::acquire","reason":"Manual Rust acquire emission; no compiler-resolved source claim"}],"capture":[{"binding":"lifecycle::acquire","actor":"1","operation":"1","point":"commit","classification":"transition"}]} *)
Acquire == /\ ~active /\ ~finished
           /\ active' = TRUE /\ UNCHANGED finished

(* @link {"bind":[{"id":"lifecycle::release","reason":"Manual Rust release emission; no compiler-resolved source claim"}],"capture":[{"binding":"lifecycle::release","actor":"1","operation":"1","point":"commit","classification":"transition"}]} *)
Release == /\ active /\ ~finished
           /\ active' = FALSE /\ UNCHANGED finished

(* @link {"bind":[{"id":"lifecycle::finish","reason":"Manual Rust finish emission; no compiler-resolved source claim"}],"capture":[{"binding":"lifecycle::finish","actor":"1","operation":"1","point":"commit","classification":"transition"}]} *)
Finish == /\ ~active /\ ~finished
          /\ finished' = TRUE /\ UNCHANGED active

Next == Acquire \/ Release \/ Finish
Spec == Init /\ [][Next]_vars
==================================================
