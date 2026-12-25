using System.Text.Json;
using System.Text.RegularExpressions;

namespace TlaLink;

public sealed record VeilSearch(long? ExploredStates, int? PropertiesChecked, string? Violation,
    int? TraceStates, int? StemStates, int? LoopStates);
public sealed record VeilArgument(string Name, JsonElement Value);
public sealed record VeilTraceStep(int Index, string Action, List<string> Bindings, List<VeilArgument> Arguments);

internal static class VeilChecks
{
    internal static bool IsStage(string kind) => kind is "veil-inductive" or "veil-model-check" or
        "veil-temporal-check" or "veil-temporal-proof";

    internal static string Claim(string stage) => stage switch {
        "veil-inductive" => "veil-inductive-safety",
        "veil-model-check" => "veil-finite-safety-deadlock",
        "veil-temporal-check" => "veil-finite-temporal",
        "veil-temporal-proof" => "veil-temporal-theorem",
        _ => throw Invalid("Unsupported Veil stage.")
    };

    internal static string Boundary(string stage) => (stage switch {
        "veil-inductive" => "Lean initialization, preservation and assertion freedom.",
        "veil-model-check" => "Reachable safety and deadlocks outside declared termination in the selected finite instance.",
        "veil-temporal-check" => "Temporal property on one finite instance, repeating terminal states.",
        "veil-temporal-proof" => "Lean temporal theorem over infinite action runs with invariant proofs; no implicit terminal stutter.",
        _ => throw Invalid("Unsupported Veil stage.")
    }) + " Conditional on model assumptions; links do not establish C# refinement.";

    private static InputException Invalid(string message) => new(ErrorCode.InvalidWorkflowInput, message);
    internal static void Validate(VeilAnalysis a)
    {
        static bool Identifier(string name) => Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z");
        if (!IsStage(a.Stage) || a.Properties.Any(p => !Identifier(p)) ||
            (a.Search ? a.Execution is not ("interpreted" or "compiled") : a.Execution != "interpreted") ||
            a.Temporal && (a.Properties.Count != 1 || string.IsNullOrWhiteSpace(a.Fairness)) ||
            !a.Temporal && a.Fairness != null ||
            !a.Search && a.Parameters != null || a.Parameters?.Any(p => !Identifier(p.Key) ||
                p.Value == null || !Regex.IsMatch(p.Value, @"\A(true|false|0|[1-9][0-9]*|Fin [1-9][0-9]*)\z")) == true)
            throw Invalid("Veil requires a supported mode, named properties, explicit temporal fairness and typed finite arguments only on searches.");
    }

    internal static string Command(VeilAnalysis a)
    {
        if (!a.Search) return "#gen_theorems";
        string args = string.Join(", ", (a.Parameters ?? []).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + " := " + p.Value));
        string command = a.Temporal ? $"#temporal_check [{a.Properties.Single()}] {a.Execution}" : $"#model_check {a.Execution}";
        return $"set_option veil.violationIsError false\n{command} {{{args}}}";
    }

    // Veil's progress registry also includes variable, model-specific state and source records.
    private sealed record Verdict(string Result, long? ExploredStates, int? PropertiesChecked,
        Violation? Violation, Trace? Trace, Lasso? Lasso, JsonElement? Error,
        TerminationReason? TerminationReason);
    private sealed record TerminationReason(string Kind);
    private sealed record Violation(string Kind, List<string>? Violates);
    private sealed record Trace(List<State> States);
    private sealed record State(int? Index, JsonElement Transition);
    private sealed record Label(string Name, List<VeilArgument> Args);
    private sealed record Lasso(List<JsonElement> Stem, List<JsonElement> Loop);
    private static readonly JsonSerializerOptions Native = new(ProjectInputs.Json) {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip,
        RespectRequiredConstructorParameters = false
    };

    internal static List<VeilTraceStep> Steps(string path, IEnumerable<FormalLinkDeclaration> links)
    {
        Trace trace = JsonSerializer.Deserialize<Verdict>(Files.Read(path), Native)?.Trace
            ?? throw Invalid("Missing Veil state trace.");
        var byAction = links.ToLookup(l => l.Endpoint.Name, l => l.Binding.Id, StringComparer.Ordinal);
        List<VeilTraceStep> steps = [];
        foreach (var state in trace.States)
        {
            var t = state.Transition;
            Label? label = t.ValueKind switch {
                JsonValueKind.String => new(t.GetString()!, []),
                JsonValueKind.Object => t.Deserialize<Label>(Native),
                _ => null
            };
            if (label?.Args == null || label.Args.Any(arg => arg == null || string.IsNullOrWhiteSpace(arg.Name) ||
                arg.Value.ValueKind == JsonValueKind.Undefined) || string.IsNullOrWhiteSpace(label.Name) || state.Index != steps.Count ||
                (steps.Count == 0) != (label.Name == "after_init"))
                throw Invalid("Missing transition or nonconsecutive Veil state index.");
            steps.Add(new(steps.Count, label.Name, byAction[label.Name].Order(StringComparer.Ordinal).ToList(), label.Args));
        }
        return steps;
    }

    internal static VeilSearch? Read(VeilAnalysis a, string path)
    {
        if (!a.Search) return null;
        Verdict v = JsonSerializer.Deserialize<Verdict>(Files.Read(path), Native)
            ?? throw Invalid("Empty Veil search result.");
        if (v.Error == null && v.Result == "no_violation_found" && v.ExploredStates > 0 &&
            v.Violation == null && v.Trace == null && v.Lasso == null &&
            (a.Temporal ? v.PropertiesChecked == 1 && v.TerminationReason == null :
                v.PropertiesChecked == null && v.TerminationReason?.Kind == "explored_all_reachable_states"))
            return new(v.ExploredStates, v.PropertiesChecked, null, null, null, null);
        if (v.Error == null && v.Result == "found_violation" && v.Violation is { } failure)
        {
            if (a.Temporal && failure.Kind == "liveness_failure" && failure.Violates?.SequenceEqual(a.Properties) == true &&
                v.Lasso is { Loop.Count: > 0, Stem: not null } loop && v.Trace == null)
                return new(null, null, failure.Kind, null, loop.Stem.Count, loop.Loop.Count);
            if (!a.Temporal && v.Trace is { States.Count: > 0 } trace && v.Lasso == null &&
                (failure.Kind == "deadlock" || failure.Kind == "safety_failure" &&
                 failure.Violates is { Count: > 0 } names && names.All(a.Properties.Contains)))
                return new(null, null, failure.Kind, trace.States.Count, null, null);
        }
        throw Invalid("Incomplete, unsupported or contradictory Veil search result; inspect search.json.");
    }

    internal static Issue? Diagnostic(VeilSearch? search) => search?.Violation switch {
        "deadlock" => new(ErrorCode.VeilDeadlock, "Reachable nonterminal deadlock; see search.json."),
        "liveness_failure" => new(ErrorCode.VeilTemporalViolation, "Temporal counterexample; see search.json stem and loop."),
        "safety_failure" => new(ErrorCode.VeilSafetyViolation, "Reachable safety violation; see search.json."),
        _ => null
    };
}
