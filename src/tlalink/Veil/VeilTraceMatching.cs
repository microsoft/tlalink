using System.Numerics;
using System.Diagnostics;
using System.Text.Json;
using TlaLink.Runtime;

namespace TlaLink;

public sealed record VeilGraphEdge(int From, int To, JsonElement Label);
public sealed record VeilGraph(List<int> Initials, List<JsonElement> States, List<VeilGraphEdge> Transitions,
    List<JsonElement>? Views = null);
public sealed record VeilWitnessStep(int From, int To, int EdgeIndex, long? EventSequence);
public sealed record VeilValueComparison(string Location, JsonElement Captured, JsonElement Native);
public sealed record VeilMismatchFrontier(int State, List<long> ConsumedEvents, int OmittedConsumedEvents,
    long ReadyEvent, string Binding, string Action, string Reason,
    List<VeilValueComparison> Comparisons, int OmittedComparisons);
public sealed record VeilTraceMatch(string Status, int ExploredStates, int QueuedStates, int ProductStateLimit,
    List<VeilWitnessStep> Witness, VeilMismatchFrontier? Frontier, string? IncompleteReason);

internal static class VeilTraceMatching
{
    private sealed record Node(int State, BigInteger Seen);
    private sealed record Selected(EventBinding Binding, VeilDeclaration Action, BigInteger Causes);
    private sealed class Frame(Node node, int count, VeilWitnessStep? incoming, IEnumerator<VeilWitnessStep> candidates)
    {
        internal Node Node { get; } = node;
        internal int Count { get; } = count;
        internal VeilWitnessStep? Incoming { get; } = incoming;
        internal IEnumerator<VeilWitnessStep> Candidates { get; } = candidates;
        internal bool Expanded { get; set; }
    }
    private sealed class SearchExpiredException : Exception;
    internal const int DefaultProductStateLimit = 100000;

    internal static bool Match(VeilGraph graph, InstrumentManifest manifest, TraceEnvelope trace,
        IReadOnlyDictionary<string, VeilDeclaration> actions, IReadOnlySet<string> hidden, int timeoutSeconds)
    {
        if (timeoutSeconds < 1) throw Invalid("Veil trace matching requires a positive timeout.");
        VeilTraceMatch result = Search(graph, manifest, trace, actions, hidden, timeoutSeconds,
            DefaultProductStateLimit);
        return result.Status switch {
            "conforms" => true, "rejected" => false,
            _ => throw Invalid("Veil trace product search incomplete: " + result.IncompleteReason)
        };
    }

    internal static VeilTraceMatch Search(VeilGraph graph, InstrumentManifest manifest, TraceEnvelope trace,
        IReadOnlyDictionary<string, VeilDeclaration> actions, IReadOnlySet<string> hidden,
        int timeoutSeconds, int productStateLimit)
    {
        if (productStateLimit is < 1 or > 1000000)
            throw Invalid("Veil trace product-state limit must be 1..1000000.");
        Stopwatch clock = Stopwatch.StartNew();
        VeilTraceMatch Incomplete(string reason, int explored, int queued) =>
            new("incomplete", explored, queued, productStateLimit, [], null, reason);
        if (!trace.Complete || trace.BindingId != manifest.BindingId || trace.Events.Length is < 1 or > 1000 ||
            trace.EventCount != trace.Events.Length || graph.States.Count == 0 || graph.Initials.Count == 0 ||
            graph.Transitions.Count > 1000000 ||
            graph.Initials.Any(i => i < 0 || i >= graph.States.Count) ||
            graph.Transitions.Any(e => e.From < 0 || e.To < 0 || e.From >= graph.States.Count || e.To >= graph.States.Count))
            throw Invalid("Incomplete trace or invalid native finite-state graph.");

        TraceEvent[] events = trace.Events;
        Dictionary<string, long> causalLast = new(StringComparer.Ordinal);
        Dictionary<string, long> observedGuards = new(StringComparer.Ordinal);
        Dictionary<int, List<(int Index, VeilGraphEdge Edge)>> outgoing = graph.Transitions
            .Select((edge, index) => (Index: index, Edge: edge))
            .GroupBy(item => item.Edge.From).ToDictionary(group => group.Key, group => group.ToList());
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
        List<Selected> selected = [];
        TraceScalar? connection = null;
        for (int i = 0; i < events.Length; i++)
        {
            if ((i & 63) == 0 && clock.Elapsed.TotalSeconds >= timeoutSeconds)
                return Incomplete("deadline", 0, 0);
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
            selected.Add(new(b, action, predecessors));
        }
        foreach (string action in hidden)
            if (!actions.TryGetValue(action, out VeilDeclaration? declaration) ||
                declaration.Kind != "action" || declaration.Parameters is { Count: > 0 })
                throw Invalid("Hidden Veil actions must be explicit nullary native actions.");

        HashSet<Node> visited = [];
        BigInteger complete = (BigInteger.One << events.Length) - 1;
        int explored = 0, queued = 0, bestCount = -1;
        Node? best = null;
        Stack<Frame> frames = new();
        try
        {
            foreach (int start in graph.Initials)
            {
                Node initial = new(start, BigInteger.Zero);
                if (visited.Contains(initial)) continue;
                if (queued >= productStateLimit) return Incomplete("product-state-budget", explored, queued);
                Push(initial, 0, null);
                while (frames.Count > 0)
                {
                    if (clock.Elapsed.TotalSeconds >= timeoutSeconds)
                        return Incomplete("deadline", explored, queued);
                    Frame frame = frames.Peek();
                    if (!frame.Expanded) { frame.Expanded = true; explored++; }
                    if (frame.Node.Seen == complete)
                        return new("conforms", explored, queued, productStateLimit,
                            frames.Reverse().Select(f => f.Incoming).OfType<VeilWitnessStep>().ToList(),
                            null, null);
                    if (!frame.Candidates.MoveNext())
                    {
                        frames.Pop().Candidates.Dispose();
                        continue;
                    }
                    VeilWitnessStep step = frame.Candidates.Current;
                    Node child = new(step.To, step.EventSequence is long sequence
                        ? frame.Node.Seen | (BigInteger.One << (int)(sequence - 1))
                        : frame.Node.Seen);
                    if (visited.Contains(child)) continue;
                    if (queued >= productStateLimit)
                        return Incomplete("product-state-budget", explored, queued);
                    Push(child, frame.Count + (step.EventSequence is null ? 0 : 1), step);
                }
            }
            return new("rejected", explored, queued, productStateLimit, [],
                Frontier(best!, selected, events, graph, outgoing, clock, timeoutSeconds), null);

            void Push(Node node, int count, VeilWitnessStep? incoming)
            {
                visited.Add(node);
                queued++;
                if (count > bestCount) (best, bestCount) = (node, count);
                frames.Push(new(node, count, incoming,
                    Candidates(node, graph, events, selected, hidden, outgoing, clock, timeoutSeconds).GetEnumerator()));
            }
        }
        catch (SearchExpiredException)
        {
            return Incomplete("deadline", explored, queued);
        }
        finally
        {
            foreach (Frame frame in frames) frame.Candidates.Dispose();
        }
    }

    private static IEnumerable<VeilWitnessStep> Candidates(Node node, VeilGraph graph, TraceEvent[] events,
        List<Selected> selected, IReadOnlySet<string> hidden,
        Dictionary<int, List<(int Index, VeilGraphEdge Edge)>> outgoing, Stopwatch clock, int timeoutSeconds)
    {
        foreach ((int edgeIndex, VeilGraphEdge edge) in outgoing.GetValueOrDefault(node.State) ?? [])
        {
            if (clock.Elapsed.TotalSeconds >= timeoutSeconds) throw new SearchExpiredException();
            (string action, JsonElement parameters) = Label(edge.Label);
            for (int i = 0; i < events.Length; i++)
            {
                if ((i & 63) == 0 && clock.Elapsed.TotalSeconds >= timeoutSeconds)
                    throw new SearchExpiredException();
                BigInteger bit = BigInteger.One << i;
                if ((node.Seen & bit) != 0 || (node.Seen & selected[i].Causes) != selected[i].Causes ||
                    selected[i].Binding.Operator != action ||
                    selected[i].Binding.Classification == "stutter" && edge.To != node.State ||
                    !ArgumentsMatch(parameters, selected[i].Action, events[i].Arguments) ||
                    !ObservationsMatch(graph, node.State, edge.To, selected[i].Binding, events[i]))
                    continue;
                yield return new(edge.From, edge.To, edgeIndex, events[i].Sequence);
            }
        }
        foreach ((int edgeIndex, VeilGraphEdge edge) in outgoing.GetValueOrDefault(node.State) ?? [])
        {
            if (clock.Elapsed.TotalSeconds >= timeoutSeconds) throw new SearchExpiredException();
            if (hidden.Contains(Label(edge.Label).Name))
                yield return new(edge.From, edge.To, edgeIndex, null);
        }
    }

    internal static bool ValidateWitness(VeilGraph graph, InstrumentManifest manifest, TraceEnvelope trace,
        IReadOnlyDictionary<string, VeilDeclaration> actions, IReadOnlySet<string> hidden, VeilTraceMatch match)
    {
        if (match.Status != "conforms" || match.Frontier != null || match.IncompleteReason != null ||
            match.Witness.Count == 0 || match.Witness.Count > match.QueuedStates ||
            match.ExploredStates > match.QueuedStates || match.QueuedStates > match.ProductStateLimit)
            return false;
        int state = match.Witness[0].From;
        if (!graph.Initials.Contains(state)) return false;
        HashSet<long> seen = [];
        foreach (VeilWitnessStep step in match.Witness)
        {
            if (step.EdgeIndex < 0 || step.EdgeIndex >= graph.Transitions.Count ||
                graph.Transitions[step.EdgeIndex] is not { } edge ||
                edge.From != state || edge.From != step.From || edge.To != step.To)
                return false;
            (string action, JsonElement arguments) = Label(edge.Label);
            if (step.EventSequence is long sequence)
            {
                if (sequence is < 1 or > 1000 || sequence > trace.Events.Length || seen.Contains(sequence))
                    return false;
                TraceEvent recorded = trace.Events[sequence - 1];
                if (recorded.Sequence != sequence || recorded.Predecessors.Any(p => !seen.Contains(p)))
                    return false;
                EventBinding? binding = manifest.Events.SingleOrDefault(b => b.Model == recorded.Model && b.Step == recorded.Step);
                if (binding?.Operator != action || !actions.TryGetValue(action, out VeilDeclaration? declaration) ||
                    hidden.Contains(action) ||
                    binding.Classification == "stutter" && edge.From != edge.To ||
                    !ArgumentsMatch(arguments, declaration, recorded.Arguments) ||
                    !ObservationsMatch(graph, step.From, step.To, binding, recorded))
                    return false;
                seen.Add(sequence);
            }
            else if (!hidden.Contains(action)) return false;
            state = step.To;
        }
        return seen.Count == trace.Events.Length;
    }

    private static VeilMismatchFrontier Frontier(Node node, List<Selected> selected,
        TraceEvent[] events, VeilGraph graph,
        Dictionary<int, List<(int Index, VeilGraphEdge Edge)>> outgoing, Stopwatch clock, int timeoutSeconds)
    {
        int index = Enumerable.Range(0, events.Length).First(i =>
            (node.Seen & (BigInteger.One << i)) == 0 &&
            (node.Seen & selected[i].Causes) == selected[i].Causes);
        EventBinding binding = selected[index].Binding;
        TraceEvent recorded = events[index];
        string reason = "action-unavailable";
        List<VeilValueComparison> compared = [];
        int priority = 0;
        foreach ((_, VeilGraphEdge edge) in outgoing.GetValueOrDefault(node.State) ?? [])
        {
            if (clock.Elapsed.TotalSeconds >= timeoutSeconds) throw new SearchExpiredException();
            if (Label(edge.Label).Name != binding.Operator) continue;
            JsonElement parameters = Label(edge.Label).Parameters;
            List<VeilValueComparison> differences = [];
            string candidate = "matching-transitions-exhausted";
            int rank = 4;
            if (!ArgumentsMatch(parameters, selected[index].Action, recorded.Arguments))
            {
                candidate = "arguments-mismatch";
                rank = 1;
                for (int i = 0; i < (selected[index].Action.Parameters?.Count ?? 0); i++)
                {
                    string parameter = selected[index].Action.Parameters![i];
                    JsonElement native = parameters.GetProperty(parameter);
                    if (!ScalarEquals(recorded.Arguments![i], native))
                        differences.Add(new(parameter, JsonSerializer.SerializeToElement(recorded.Arguments[i], Files.Json), native));
                }
            }
            else if (binding.Classification == "stutter" && edge.From != edge.To)
            {
                candidate = "stutter-post-state-mismatch";
                rank = 2;
            }
            else if (!ObservationsMatch(graph, edge.From, edge.To, binding, recorded))
            {
                candidate = "observation-mismatch";
                rank = 2;
                JsonElement state = graph.States[binding.Point == "invoke" ? edge.From : edge.To];
                foreach (Observation observation in binding.Observations)
                {
                    JsonElement native = state.GetProperty(observation.Operator);
                    TraceScalar captured = recorded.Observations[observation.Id];
                    if (!ScalarEquals(captured, native))
                        differences.Add(new(observation.Id, JsonSerializer.SerializeToElement(captured, Files.Json), native));
                }
                foreach (StateObservation mapping in binding.States ?? [])
                    foreach (StateObservationField field in mapping.Fields)
                    {
                        JsonElement native = graph.Views![edge.To].GetProperty(mapping.Instance).GetProperty(field.Name);
                        TraceScalar captured = recorded.States![mapping.Instance][field.Name];
                        if (!ScalarEquals(captured, native))
                        {
                            candidate = "primitive-view-mismatch";
                            rank = 3;
                            differences.Add(new(mapping.Instance + "." + field.Name,
                                JsonSerializer.SerializeToElement(captured, Files.Json), native));
                        }
                    }
            }
            if (rank > priority) (reason, compared, priority) = (candidate, differences, rank);
            if (rank == 4) break;
        }
        List<long> consumed = Enumerable.Range(1, events.Length).Where(i =>
            (node.Seen & (BigInteger.One << (i - 1))) != 0).Select(i => (long)i).ToList();
        const int maxConsumed = 64, maxCompared = 8;
        return new(node.State, consumed.Take(maxConsumed).ToList(), Math.Max(0, consumed.Count - maxConsumed),
            recorded.Sequence, binding.Binding, binding.Operator, reason,
            compared.Take(maxCompared).ToList(), Math.Max(0, compared.Count - maxCompared));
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
