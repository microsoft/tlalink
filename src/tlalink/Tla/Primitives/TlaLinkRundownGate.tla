-------------------------- MODULE TlaLinkRundownGate --------------------------
(* Rundown gate kind: admitted operations retain ownership until successful  *)
(* or failed settlement. Close rejects later admission and signals only when  *)
(* every admitted operation has settled. Failure state is sticky.             *)
EXTENDS Naturals
CONSTANT Instances
VARIABLE state

InitState == [i \in Instances |->
    [active |-> 0, closed |-> FALSE, signaled |-> FALSE, failed |-> FALSE]]
Init == state = InitState

TypeOK == state \in [Instances ->
    [active : Nat, closed : BOOLEAN, signaled : BOOLEAN, failed : BOOLEAN]]

Invariant == \A i \in Instances :
    state[i].signaled => state[i].closed /\ state[i].active = 0

TryEnterEnabled(s, i, ok) == ok = ~s[i].closed
TryEnterApply(s, i, ok) == IF ok THEN [s EXCEPT ![i].active = @ + 1] ELSE s
TryEnter(i, ok) == TryEnterEnabled(state, i, ok) /\ state' = TryEnterApply(state, i, ok)

CompleteSuccessEnabled(s, i) == s[i].active > 0
CompleteSuccessApply(s, i) ==
    [s EXCEPT ![i].active = @ - 1,
              ![i].signaled = s[i].closed /\ s[i].active = 1]
CompleteSuccess(i) ==
    CompleteSuccessEnabled(state, i) /\ state' = CompleteSuccessApply(state, i)

CompleteFailureEnabled(s, i) == s[i].active > 0
CompleteFailureApply(s, i) ==
    [s EXCEPT ![i].active = @ - 1,
              ![i].signaled = s[i].closed /\ s[i].active = 1,
              ![i].failed = TRUE]
CompleteFailure(i) ==
    CompleteFailureEnabled(state, i) /\ state' = CompleteFailureApply(state, i)

CloseEnabled(s, i) == TRUE
CloseApply(s, i) ==
    [s EXCEPT ![i].closed = TRUE, ![i].signaled = s[i].active = 0]
Close(i) == CloseEnabled(state, i) /\ state' = CloseApply(state, i)

CanWaitDrained(i) == state[i].signaled
HasFailure(i) == state[i].failed

Internal(i) == FALSE
Fairness == \A i \in Instances : WF_state(Internal(i))

View(i) == [active |-> state[i].active, closed |-> state[i].closed,
    signaled |-> state[i].signaled, failed |-> state[i].failed]
================================================================================
