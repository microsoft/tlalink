---------------- MODULE Gate ----------------
VARIABLE active, closed
vars == <<active, closed>>
Init == active = FALSE /\ closed = FALSE

(* @link {"bind":[{"id":"gate::active","reason":"Lock-consistent Rust state observation"}],"capture":[{"binding":"gate::active","guard":"state","type":"bool"}]} *)
Active == active

(* @link {"bind":[{"id":"gate::acquire","reason":"Rust acquire after guarded state publication"}],"capture":[{"binding":"gate::acquire","actor":"1","operation":"1","arguments":["credit"],"argument_types":["int"],"point":"commit","classification":"transition","observe":["gate::active"]}]} *)
Acquire(credit) == /\ credit = 1 /\ ~active /\ ~closed
                   /\ active' = TRUE /\ UNCHANGED closed

(* @link {"bind":[{"id":"gate::release","reason":"Successful structured Drop releases the guarded state"}],"capture":[{"binding":"gate::release","actor":"1","operation":"1","point":"cleanup","classification":"transition","observe":["gate::active"]}]} *)
Release == /\ active /\ active' = FALSE /\ UNCHANGED closed

(* @link {"bind":[{"id":"gate::close","reason":"Completed close must follow release"}],"capture":[{"binding":"gate::close","actor":"1","operation":"1","point":"complete","classification":"transition","observe":["gate::active"]}]} *)
Close == /\ ~active /\ ~closed /\ closed' = TRUE /\ UNCHANGED active
Next == Acquire(1) \/ Release \/ Close
Spec == Init /\ [][Next]_vars
==================================================
