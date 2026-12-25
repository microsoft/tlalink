# Structured Rust correspondence and backend parity

This independently synthetic profile uses ordinary safe Rust, a local path
dependency, a mutex-protected gate and a `Drop`-owned ticket.

The focused `--rust-next` suite:

- resolves exact native Rust declaration IDs and updates model-owned `@link`
  selectors without changing Rust source;
- inspects those links through authoritative TLA+ and Veil endpoints;
- checks typed arguments and lock-consistent observations;
- matches normal and cross-thread `Drop` release traces on both TLC and Veil;
- rejects a completed leaked-operation trace on both backends;
- rechecks archived native evidence;
- kernel-checks separate Lean initial/step/history safety theorems.

The recorder uses operation/thread/guard order and explicit handoff causes,
never timestamps or a global model ordering. Passing traces do not establish
general Rust refinement, and Lean theorems prove the authored model only.

The supported profile requires explicit context inputs and unambiguous native
declarations/call targets. Generated/procedural-macro context, registry
dependencies, statement selectors, arbitrary alias/CFG reasoning and automatic
instrumentation remain outside this increment.
