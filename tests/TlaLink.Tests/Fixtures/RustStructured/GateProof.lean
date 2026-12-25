import Std

namespace StructuredGate
structure State where
  active : Bool
  closed : Bool

def Safe (state : State) : Prop := state.closed = true → state.active = false

inductive Step : State → State → Prop where
  | acquire (state : State) (hActive : state.active = false) (hClosed : state.closed = false) :
      Step state { state with active := true }
  | release (state : State) : Step state { state with active := false }
  | close (state : State) (hActive : state.active = false) : Step state { state with closed := true }

theorem initial_safe : Safe { active := false, closed := false } := by
  simp [Safe]

theorem step_preserves {before after : State} (hStep : Step before after) :
    Safe after := by
  cases hStep <;> simp_all [Safe]

inductive History : State → State → Prop where
  | refl (state : State) : History state state
  | tail {first middle last : State} : History first middle → Step middle last → History first last

theorem history_preserves {before after : State} (hSafe : Safe before)
    (history : History before after) : Safe after := by
  induction history with
  | refl => exact hSafe
  | tail _ step _ => exact step_preserves step
end StructuredGate
