# Veil primitive kinds

These Lean modules define reusable synchronization contracts for Veil models.
They are copied into TlaLink's deployed `veil-primitives/` directory.

Select a standard helper through a schema-4 primitive manifest and import it
from the authored model:

```lean
public meta import TlaLinkRundownGate
public import TlaLinkRundownGate
```

Helpers expose:

- a `State` type and `initial` value;
- enabled predicates and pure transition functions;
- wait/query predicates;
- scalar `view<Field>` functions for trace state mapping.

An authored action must preserve each source-visible phase rather than collapse
admission, callbacks, settlement and joining into one transition. Native
elaboration confirms referenced helper operators and types, not C# refinement.

When adding a kind:

1. Add `TlaLink<Kind>.lean`.
2. Register the kind in `Common/Primitives.cs`.
3. Add positive and broken-model controls under
   `tests/TlaLink.Tests/Fixtures/VeilPrimitiveKinds`.
4. Add the matching TLA+ kind and TLC controls.
5. Run the core, primitive-kind and Veil native test selections.

Keep the TLA+ and Veil implementations behaviorally aligned through independent
controls; do not describe them as automatically equivalent.
