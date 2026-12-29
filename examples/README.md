# Examples

Synthetic examples that show how TlaLink connects C# code to formal
models and keeps the evidence. They are demonstrations, not acceptance
policies for your own system.

| Example | What it shows | Tools needed |
|---|---|---|
| [Demo](Demo.cs) and its [model](Demo.tla) | Linking a C# class to a TLA+ model with `@link` annotations, and reviewing those links. | TLA+ tools |
| [Components](Components/README.md) | The project layout in its smallest form: a root project, checks beside the code, and shared inputs and time limits. | TLA+ tools |
| [Workflow](Workflow/README.md) | A complete project: model checking, checking a recorded C# execution against a model, Dafny comparisons and a human review gate. | TLA+ tools, Dafny |
| [Evidence](Evidence/README.md) | C# regression tests and a Dafny proof checked together, with a pending correspondence review. | Dafny, .NET SDK |
| [Resumable imports](ResumableImports/README.md) | Two compiled clients compete for one permit. Check cleanup on success and failure, then remove the release. | LeanCIL, Lean 4.35, .NET 11, PowerShell 7 |
| [Apalache](Apalache/README.md) | Symbolic TLA+ checks: type checking, bounded safety, induction and expected rejections. | TLA+ tools, Apalache |
| [Integrated](Integrated/README.md) | Comparing selected C# calls with verified Dafny methods, alongside a TLA+ model. | TLA+ tools, Dafny |
| [P](P/README.md) | Linking C# to a P state machine and exploring it with PChecker. | P |
| [Dispatcher](Dispatcher/README.md) | A larger shared admission/retry/cancellation/drain campaign, including native extended-P engines, defect controls and measured limitations. | Selected backends; extended P uses separate pinned artifact/solver setup |

Every project example uses the same layout: a small root `tlalink.project.json`
selects `component.json` files kept beside the code they check, and a separate
`verification/requirements.json` states what counts as acceptable evidence.
The root also selects one annotation version; `@link` comments contain only
the code/model binding.

Run commands from the repository root. Each checker is installed separately
and pinned in the local `.tools` cache; see the
[setup instructions](../REFERENCE.md#requirements-and-build).

## Demo

[Demo.cs](Demo.cs) is a lock-protected counter. The formal comments in
[Demo.tla](Demo.tla) select its field
`active` and the two locked updates to the state and steps of the PlusCal
algorithm in [Demo.tla](Demo.tla). Review the links for one step:

```powershell
.\TlaLink.ps1 tla review --annotation-version 4 --source .\examples\Demo.cs --scope .\examples\demo-scope.json --target demo --model .\examples\Demo.tla --jar .\.tools\tla\v1.8.0\tla2tools.jar --step demo::Admit
```

This checks that the annotations resolve on both sides. It does not run the
C# or prove that the model describes it correctly. The PlusCal algorithm
describes one `Open` followed by one `Release`, not arbitrary repeated calls,
unmatched releases, or general concurrent use of the C# class. Its program
counter and terminating stutter are model control, not additional C# bindings.
