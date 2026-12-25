# TLA+ primitive kinds

These modules define reusable abstract synchronization contracts for TLA+
models. They are copied into TlaLink's deployed `primitives/` directory.

Use a standard kind by setting `primitive_kind` in a schema-4 primitive
manifest. Do not reference these files through consumer-specific paths.

Each module provides:

- `InitState`, `Init`, `TypeOK` and `Invariant`;
- pure `<Action>Enabled` and `<Action>Apply` operators;
- stateful action operators;
- wait predicates where applicable;
- `View` for supported trace state mappings;
- `Internal` and `Fairness`.

Model multi-step source behavior as multiple visible actions. Referencing a kind
operator proves neither that the C# applies it correctly nor that a whole method
is atomic. Primitive verification and current source correspondence review are
separate requirements.

When adding a kind:

1. Add `TlaLink<Kind>.tla`.
2. Register its `primitive_kind` in `Common/Primitives.cs`.
3. Add a positive TLC harness, reachability witness and named broken-kind
   control under `tests/TlaLink.Tests/Fixtures/PrimitiveKinds`.
4. Add the equivalent independently implemented Veil helper and controls.
5. Document its operators, views, assumptions and limits in `REFERENCE.md`.

TLA+ and Veil kinds share manifest vocabulary but are not translated or assumed
equivalent automatically.
