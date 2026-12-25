namespace TlaLink;

public static class ExecutionSemantics
{
    public static string Version(string stageKind) => stageKind switch {
        "tlc" or "trace" or "inputs" => "tla-1",
        "veil-inductive" or "veil-model-check" or "veil-temporal-check" or
            "veil-temporal-proof" or "veil-trace" => "veil-1",
        "lean-verify" => "lean-1",
        "leancil-verify" => "leancil-1",
        "csharp-regression" => "regression-1",
        "rust-trace" => "rust-trace-2",
        "rust-source" => "rust-source-2",
        "dafny-verify" or "inspect" or "verify" or "oracle" => "dafny-1",
        "apalache-typecheck" or "apalache-check" or "apalache-inductive" => "apalache-1",
        "p-inspect" or "p-pchecker" or "p-pex" or "p-psym" or "p-pverifier" or "p-pobserve" => "p-1",
        "synchronization" => "synchronization-1",
        _ => throw new InputException(ErrorCode.InvalidWorkflowInput,
            "No execution-semantics version is declared for stage kind: " + stageKind)
    };

    public static string Key(string stageKind) => "tool:stage-semantics:" + stageKind;
}
