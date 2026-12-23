using System.Numerics;
using System.Diagnostics;
using System.Text.Json;
using TlaLink.Runtime;

namespace TlaLink;

public sealed record VeilGraphEdge(int From, int To, JsonElement Label);
public sealed record VeilGraph(List<int> Initials, List<JsonElement> States, List<VeilGraphEdge> Transitions,
    List<JsonElement>? Views = null);

internal static class VeilTraceMatching
{
    private sealed record Node(int State, BigInteger Seen);

    internal static bool Match(VeilGraph graph, InstrumentManifest manifest, TraceEnvelope trace,
        IReadOnlyDictionary<string, VeilDeclaration> actions, IReadOnlySet<string> hidden, int timeoutSeconds)
    {
        if (timeoutSeconds < 1) throw Invalid("Veil trace matching requires a positive timeout.");
        Stopwatch clock = Stopwatch.StartNew();
        if (!trace.Complete || trace.BindingId != manifest.BindingId || trace.Events.Length is < 1 or > 1000 ||
            trace.EventCount != trace.Events.Length || graph.States.Count == 0 || graph.Initials.Count == 0 ||
            graph.Transitions.Count > 1000000 ||
            graph.Initials.Any(i => i < 0 || i >= graph.States.Count) ||
            graph.Transitions.Any(e => e.From < 0 || e.To < 0 || e.From >= graph.States.Count || e.To >= graph.States.Count))
            throw Invalid("Incomplete trace or invalid native finite-state graph.");

        TraceEvent[] events = trace.Events;
        Dictionary<string, long> causalLast = new(StringComparer.Ordinal);
        Dictionary<string, long> observedGuards = new(StringComparer.Ordinal);
        Dictionary<int, List<VeilGraphEdge>> edges = graph.Transitions.GroupBy(e => e.From)
            .ToDictionary(g => g.Key, g => g.ToList());
        foreach (VeilGraphEdge edge in graph.Transitions)
        {
            (string name, JsonElement values) = Label(edge.Label);
            if (!actions.TryGetValue(name, out VeilDeclaration? declaration) ||
                declaration.Kind != "action" ||
                (declaration.Parameters?.Count ?? 0) != (values.ValueKind == JsonValueKind.Object
                    ? values.EnumerateObject().Count() : 0) ||
                (declaration.Parameters?.Count ?? 0) == 0 && values.ValueKind != JsonValueKind.Undefined ||
                declaration.Parameters?.Any(p => !values.TryGetProperty(p, out _)) == true ||
                values.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
                throw Invalid("Native Veil transition label disagrees with an authored action.");
            if (hidden.Contains(name) && values.ValueKind != JsonValueKind.Undefined)
                throw Invalid("A hidden Veil action cannot carry unmodeled arguments.");
        }
        List<(EventBinding Binding, VeilDeclaration? Action, BigInteger Causes)> selected = [];
        TraceScalar? connection = null;
        for (int i = 0; i < events.Length; i++)
        {
            if ((i & 63) == 0 && clock.Elapsed.TotalSeconds >= timeoutSeconds)
                throw Invalid("Veil trace product-state search exceeded its timeout.");
            TraceEvent e = events[i];
            if (e.Sequence != i + 1 || e.Connection is null || !e.Connection.IsIdentity ||
                e.Actor is null || !e.Actor.IsIdentity || e.Operation is null || !e.Operation.IsIdentity ||
                e.Thread <= 0 || e.Guard is <= 0 || e.Predecessors is null || e.Causes is null ||
                e.Observations is null)
                throw Invalid("Invalid trace identities or causal metadata.");
            if (connection != null && !IdentityEquals(connection, e.Connection))
                throw Invalid("Veil trace supports one model connection.");
            connection = e.Connection;
            EventBinding b = manifest.Events.SingleOrDefault(b => b.Model == e.Model && b.Step == e.Step)
                ?? throw Invalid("Unmapped Veil event.");
            if (e.Point != b.Point || e.Classification != b.Classification ||
                b.Classification is not ("transition" or "stutter") || b.Entity || e.Entity != null)
                throw Invalid("Event metadata or Veil capture shape disagrees with its binding.");
            if (e.Guard == null && b.Observations.Count > 0)
                throw Invalid("An observed state requires a source guard.");
            if (b.Observations.Count != e.Observations.Count ||
                b.Observations.Any(o => o.Arity != 0 || !e.Observations.ContainsKey(o.Id)))
                throw Invalid("Missing or unsupported Veil state observation.");
            foreach (Observation observation in b.Observations)
            {
                string identity = JsonSerializer.Serialize(new object?[] { e.Model, e.Connection, observation.Id });
                if (observedGuards.TryGetValue(identity, out long guard) && guard != e.Guard)
                    throw Invalid("One observed state changed source guards.");
                observedGuards[identity] = e.Guard!.Value;
                if (!ScalarType(e.Observations[observation.Id], observation.Type))
                    throw Invalid("Veil state observation has the wrong scalar type.");
            }
            List<StateObservation> mappedStates = b.States ?? [];
            Dictionary<string, Dictionary<string, TraceScalar>> capturedStates = e.States ?? [];
            if (e.States is { Count: 0 } || mappedStates.Count != capturedStates.Count ||
                mappedStates.Count > 0 && (b.Point is not ("commit" or "complete") ||
                    graph.Views?.Count != graph.States.Count))
                throw Invalid("Veil primitive snapshots require matching post-state mappings and native views.");
            foreach (StateObservation mapped in mappedStates)
            {
                if (!capturedStates.TryGetValue(mapped.Instance, out Dictionary<string, TraceScalar>? fields) ||
                    fields.Count != mapped.Fields.Count || mapped.Fields.Any(f =>
                        !fields.TryGetValue(f.Name, out TraceScalar? value) || !ScalarType(value, f.Type)))
                    throw Invalid("Veil primitive snapshot disagrees with its typed state mapping.");
            }
            if (!actions.TryGetValue(b.Operator, out VeilDeclaration? action) ||
                action.Kind != "action" || hidden.Contains(b.Operator))
                throw Invalid("Veil action is missing, not visible, or has a conflicting hidden mapping.");
            if (b.Classification == "transition")
            {
                int count = action.Parameters?.Count ?? 0;
                if (count != (b.ArgumentTypes?.Count ?? 0) || count != (e.Arguments?.Length ?? 0) ||
                    count > 8 || (action.Parameters?.Distinct(StringComparer.Ordinal).Count() ?? 0) != count)
                    throw Invalid("Veil action arity does not match recorded typed arguments.");
                for (int j = 0; j < count; j++)
                    if (!ScalarType(e.Arguments![j], b.ArgumentTypes![j]))
                        throw Invalid("Veil action argument has the wrong scalar type.");
            }
            else if (e.Arguments is { Length: > 0 } || b.ArgumentTypes is { Count: > 0 } ||
                action.Parameters is { Count: > 0 })
                throw Invalid("Veil stutter requires a nullary native action without captured arguments.");

            static bool ValidEdges(long[] values, long sequence) =>
                values.Distinct().Count() == values.Length && values.All(p => p > 0 && p < sequence);
            if (!ValidEdges(e.Causes, e.Sequence) || !ValidEdges(e.Predecessors, e.Sequence))
                throw Invalid("Invalid trace causal dependency.");
            string operation = "operation:" + JsonSerializer.Serialize(new object[] { e.Connection, e.Actor, e.Operation });
            string? guardKey = e.Guard == null ? null : "guard:" + e.Guard.Value;
            string thread = "thread:" + e.Thread;
            HashSet<long> expected = [.. e.Causes];
            if (causalLast.TryGetValue(operation, out long previous)) expected.Add(previous);
            if (guardKey != null && causalLast.TryGetValue(guardKey, out previous)) expected.Add(previous);
            if (causalLast.TryGetValue(thread, out previous)) expected.Add(previous);
            if (!expected.SetEquals(e.Predecessors))
                throw Invalid("Causal predecessors disagree with operation, guard or thread order.");
            causalLast[operation] = e.Sequence;
            if (guardKey != null) causalLast[guardKey] = e.Sequence;
            causalLast[thread] = e.Sequence;
            BigInteger predecessors = BigInteger.Zero;
            foreach (long p in e.Predecessors) predecessors |= BigInteger.One << (int)(p - 1);
            selected.Add((b, action, predecessors));
        }
        foreach (string action in hidden)
            if (!actions.TryGetValue(action, out VeilDeclaration? declaration) ||
                declaration.Kind != "action" || declaration.Parameters is { Count: > 0 })
                throw Invalid("Hidden Veil actions must be explicit nullary native actions.");

        Queue<Node> pending = new();
        HashSet<Node> visited = [];
        foreach (int start in graph.Initials)
            if (visited.Add(new(start, BigInteger.Zero))) pending.Enqueue(new(start, BigInteger.Zero));
        BigInteger complete = (BigInteger.One << events.Length) - 1;
        while (pending.TryDequeue(out Node? node))
        {
            if (clock.Elapsed.TotalSeconds >= timeoutSeconds)
                throw Invalid("Veil trace product-state search exceeded its timeout.");
            if (node.Seen == complete) return true;
            foreach (VeilGraphEdge edge in edges.GetValueOrDefault(node.State) ?? [])
            {
                (string action, JsonElement parameters) = Label(edge.Label);
                if (hidden.Contains(action)) Enqueue(new(edge.To, node.Seen));
                for (int i = 0; i < events.Length; i++)
                {
                    BigInteger bit = BigInteger.One << i;
                    if ((node.Seen & bit) != 0 || (node.Seen & selected[i].Causes) != selected[i].Causes ||
                        selected[i].Binding.Operator != action ||
                        selected[i].Binding.Classification == "stutter" && edge.To != node.State ||
                        !ArgumentsMatch(parameters, selected[i].Action!, events[i].Arguments) ||
                        !ObservationsMatch(graph, node.State, edge.To, selected[i].Binding, events[i]))
                        continue;
                    Enqueue(new(edge.To, node.Seen | bit));
                }
            }
            void Enqueue(Node candidate)
            {
                if (visited.Add(candidate)) pending.Enqueue(candidate);
            }
        }
        return false;
    }

    private static (string Name, JsonElement Parameters) Label(JsonElement label)
    {
        if (label.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(label.GetString()))
            return (label.GetString()!, default);
        if (label.ValueKind == JsonValueKind.Object)
        {
            JsonProperty[] entries = label.EnumerateObject().ToArray();
            if (entries.Length == 1 && entries[0].Value.ValueKind == JsonValueKind.Object)
                return (entries[0].Name, entries[0].Value);
        }
        throw Invalid("Unsupported native Veil action label.");
    }

    private static bool ArgumentsMatch(JsonElement values, VeilDeclaration declaration, TraceScalar[]? arguments)
    {
        List<string> parameters = declaration.Parameters ?? [];
        if (parameters.Count == 0) return values.ValueKind == JsonValueKind.Undefined &&
            arguments is not { Length: > 0 };
        if (values.ValueKind != JsonValueKind.Object || values.EnumerateObject().Count() != parameters.Count ||
            arguments?.Length != parameters.Count) return false;
        for (int i = 0; i < parameters.Count; i++)
            if (!values.TryGetProperty(parameters[i], out JsonElement value) || !ScalarEquals(arguments[i], value))
                return false;
        return true;
    }

    private static bool ObservationsMatch(VeilGraph graph, int before, int after, EventBinding binding, TraceEvent e)
    {
        JsonElement state = graph.States[binding.Point == "invoke" ? before : after];
        if (state.ValueKind != JsonValueKind.Object) throw Invalid("Unsupported Veil state representation.");
        foreach (Observation observation in binding.Observations)
        {
            if (!state.TryGetProperty(observation.Operator, out JsonElement value) ||
                value.ValueKind is not (JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False))
                throw Invalid("Native Veil state lacks a supported scalar observation: " + observation.Operator);
            if (!ScalarEquals(e.Observations[observation.Id], value)) return false;
        }
        foreach (StateObservation mapping in binding.States ?? [])
        {
            JsonElement view = graph.Views![after];
            if (view.ValueKind != JsonValueKind.Object ||
                !view.TryGetProperty(mapping.Instance, out JsonElement instance) ||
                instance.ValueKind != JsonValueKind.Object ||
                instance.EnumerateObject().Count() != mapping.Fields.Count)
                throw Invalid("Native Veil view is missing a selected primitive instance or field.");
            foreach (StateObservationField field in mapping.Fields)
            {
                if (!instance.TryGetProperty(field.Name, out JsonElement native) ||
                    native.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String))
                    throw Invalid("Native Veil view lacks a supported mapped scalar: " + field.Name);
                if (!ScalarEquals(e.States![mapping.Instance][field.Name], native)) return false;
            }
        }
        return true;
    }

    private static bool ScalarEquals(TraceScalar scalar, JsonElement native) => scalar.Kind switch
    {
        JsonValueKind.Number => native.ValueKind == JsonValueKind.Number &&
            (native.TryGetInt64(out long value)
                ? scalar.Integer == value
                : throw Invalid("Native Veil integer is outside the recorded scalar range.")),
        JsonValueKind.String => native.ValueKind == JsonValueKind.String && scalar.Text == native.GetString(),
        JsonValueKind.True or JsonValueKind.False => native.ValueKind is JsonValueKind.True or JsonValueKind.False &&
            scalar.Boolean == native.GetBoolean(),
        _ => throw Invalid("Unsupported trace scalar.")
    };

    private static bool IdentityEquals(TraceScalar x, TraceScalar y) =>
        x.Kind == y.Kind && (x.Kind == JsonValueKind.Number ? x.Integer == y.Integer : x.Text == y.Text);

    private static bool ScalarType(TraceScalar value, string type) => type switch
    {
        "int" => value.Kind == JsonValueKind.Number,
        "bool" => value.Kind is JsonValueKind.True or JsonValueKind.False,
        "string" => value.Kind == JsonValueKind.String,
        _ => throw Invalid("Unsupported Veil scalar type.")
    };

    private static InputException Invalid(string message) => new(ErrorCode.InvalidTrace, message);
}
