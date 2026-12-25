# From a guarded increment to a concurrent gate

**Lamp** is single-threaded. [Raise](Lamp.cs) records every button press, but
only `if (Level < 3) Level++;` can change the level. The [model](Lamp.lean)
links that `IfStatement`, starts at zero and proves the level stays at most
three. Presses at the limit leave the modeled state unchanged. Three successful
presses reach the boundary. The proof would not justify concurrent calls.

**Gate** has three [critical sections](Gate.cs). The [model](Gate.lean)
links each `LockStatement`, including its guards, but not the attempt counter.
Enter, leave and close can occur in that order. Close while occupied and enter
after close fail without changing modeled state. The invariant is that a closed
gate is empty. It does not say who can leave, whether work finishes, or whether
the gate eventually closes. Review the shared lock and every writer separately.

## Run

On Windows use the `Ubuntu` WSL distribution. In an x86-64 Ubuntu shell with
Git, curl, tar, zstd, unzip, clang, lld, libc++ and libc++abi, run `bash scripts/Initialize-Veil.sh`
from the checkout. This downloads the pinned Lean and Veil releases and builds
dependencies under `~/.local/share/tlalink/tools/veil`, not the mounted checkout.
Allow several GB. Only run with trusted model sources.

From the repository root in PowerShell:

```powershell
$dir = '.\examples\Veil'
$project = "$dir\tlalink.project.json"
.\TlaLink.ps1 links inspect --annotation-version 4 --scope "$dir\lamp-scope.json" --target lamp --source "$dir\Lamp.cs" --section source --section model --include-unlinked false --format text --timeout 120
.\TlaLink.ps1 links check --annotation-version 4 --scope "$dir\gate-scope.json" --target gate --source "$dir\Gate.cs" --timeout 120
.\TlaLink.ps1 project check --project $project --scenario lamp
.\TlaLink.ps1 project run --project $project --scenario lamp --output .\Results\lamp-new
.\TlaLink.ps1 project accept --project $project --run .\Results\lamp-new
.\TlaLink.ps1 project run --project $project --scenario gate --output .\Results\gate-new
.\TlaLink.ps1 project accept --project $project --run .\Results\gate-new
```

Use new output directories each time. Lamp checks six inductive obligations,
explores the finite state graph, checks eventual saturation, and proves a
separate next-step property with `prove_temporal_by`. Its at-limit action
models another press after saturation, so infinite action runs exist.
There is no idle action below the limit: eventual saturation assumes continued
presses, not that a user will press the button. Gate requires eight inductive
obligations. Lamp's policy requires all four stages; Gate
intentionally remains unaccepted until a human reviews correspondence.

For larger finite instances, set `"execution": "compiled"` on a separate
`veil-analysis` config. This retains a native Lake build in the run's evidence
directory; keep the selected model and property fixed when comparing with
interpreted search. [The compiled lamp config](lamp-compiled.json) and
[temporal config](lamp-temporal-compiled.json) exercise both routes.

CI runs the separate `--veil` native test selection on Linux after explicit
pinned Lean/Veil setup. The [native controls](../../tests/TlaLink.Tests/VeilTests.cs) change the counter
on a disposable copy, then change `<` to `<=`. The counter change preserves
the link but makes the old evidence stale. The guard change breaks the link.
With a matching defective model the link resolves again, but Lean cannot prove
preservation: from level 3 the defective action reaches 4.

The [synthetic primitive gate](../../tests/TlaLink.Tests/Fixtures/VeilPrimitives/GateModel.lean)
uses a shipped Veil-native kind, explicit model-owned instance and
operation-site links. Its named premature-signal mutant rejects independently
under Veil safety and the source-region operator-reference check. The
[capture variant](../../tests/TlaLink.Tests/Fixtures/VeilPrimitives/GateTrace.lean)
and [native trace controls](../../tests/TlaLink.Tests/VeilTraceTests.cs) check
recorded C# events against a finite native graph and its primitive views.
These checks leave source correspondence and human inspection distinct from
model results.
