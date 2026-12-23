----------------------------- MODULE MCBrokenRundownGateEarlyDrain -----------------------------
EXTENDS Naturals, FiniteSets
CONSTANTS gate, Callers
Instances == {gate}
VARIABLES rundown, phase, closer
vars == <<rundown, phase, closer>>

G == INSTANCE BrokenRundownGateEarlyDrain WITH Instances <- Instances, state <- rundown

Init ==
    /\ G!Init
    /\ phase = [c \in Callers |-> "idle"]
    /\ closer = "open"

Move(c, from, to) == phase[c] = from /\ phase' = [phase EXCEPT ![c] = to]

TryEnter(c, ok) ==
    /\ Move(c, "idle", IF ok THEN "active" ELSE "rejected")
    /\ G!TryEnter(gate, ok)
    /\ UNCHANGED closer

CompleteSuccess(c) ==
    /\ Move(c, "active", "success")
    /\ G!CompleteSuccess(gate)
    /\ UNCHANGED closer

CompleteFailure(c) ==
    /\ Move(c, "active", "failed")
    /\ G!CompleteFailure(gate)
    /\ UNCHANGED closer

Close ==
    /\ closer = "open"
    /\ closer' = "closed"
    /\ G!Close(gate)
    /\ UNCHANGED phase

WaitDrained ==
    /\ closer = "closed"
    /\ G!CanWaitDrained(gate)
    /\ closer' = "drained"
    /\ UNCHANGED <<rundown, phase>>

Terminated ==
    /\ closer = "drained"
    /\ \A c \in Callers : phase[c] \in {"success", "failed", "rejected"}
    /\ UNCHANGED vars

Next ==
    \/ \E c \in Callers, ok \in BOOLEAN : TryEnter(c, ok)
    \/ \E c \in Callers : CompleteSuccess(c) \/ CompleteFailure(c)
    \/ Close
    \/ WaitDrained
    \/ Terminated

Spec == Init /\ [][Next]_vars /\ G!Fairness

KindTypeOK == G!TypeOK
KindInvariant == G!Invariant
CountMatches == rundown[gate].active = Cardinality({c \in Callers : phase[c] = "active"})
FailureObserved == rundown[gate].failed = \E c \in Callers : phase[c] = "failed"
DrainedMeansSettled == closer = "drained" =>
    \A c \in Callers : phase[c] # "active"
NoDrainWitness == closer # "drained"
================================================================================
