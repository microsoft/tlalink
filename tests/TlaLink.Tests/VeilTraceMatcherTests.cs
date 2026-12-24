using System.Text.Json;
using TlaLink.Runtime;

namespace TlaLink.Tests;

internal static class VeilTraceMatcherTests
{
    private static JsonElement Json(string value) => JsonDocument.Parse(value).RootElement.Clone();

    internal static void Register(Action<string, Action> test)
    {
        test("Veil product search takes a direct witness through independent self-loops", () =>
        {
            const int count = 30;
            VeilGraph graph = new([0], [Json("{}")], [new(0, 0, Json("\"tick\""))]);
            EventBinding binding = new("demo", "demo::tick", "tick", 0, "commit", "transition", [])
                { Binding = "demo::tick" };
            InstrumentManifest manifest = new(Schema.Version, "self-loop", [], [], [binding], "");
            TraceEvent[] events = Enumerable.Range(1, count).Select(i => new TraceEvent(i, "demo",
                "demo::tick", "commit", "transition", TraceScalar.From(1), TraceScalar.From(i),
                TraceScalar.From(i), [], null, i, [], [])).ToArray();
            TraceEnvelope trace = new(Schema.Version, "trace", "self-loop", true, count,
                "", "", "", [], events, "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["tick"] = new("tick", "action", 0, 1)
            };
            VeilTraceMatch result = VeilTraceMatching.Search(graph, manifest, trace, actions,
                new HashSet<string>(), 5, count + 1);
            CoreTests.Equal("conforms", result.Status);
            CoreTests.Equal(count + 1, result.QueuedStates);
            CoreTests.Equal(count, result.Witness.Count);
            CoreTests.Equal(true, VeilTraceMatching.ValidateWitness(graph, manifest, trace, actions,
                new HashSet<string>(), result));
            CoreTests.Equal(false, VeilTraceMatching.ValidateWitness(graph, manifest, trace, actions,
                new HashSet<string>(), result with { Witness = [.. result.Witness.Skip(1)] }));
            TraceEnvelope dependent = trace with { EventCount = 2, Events = [
                events[0] with { Actor = TraceScalar.From(1), Operation = TraceScalar.From(1), Thread = 1 },
                events[1] with { Actor = TraceScalar.From(1), Operation = TraceScalar.From(1),
                    Thread = 1, Predecessors = [1] }
            ] };
            VeilTraceMatch ordered = VeilTraceMatching.Search(graph, manifest, dependent, actions,
                new HashSet<string>(), 5, 3);
            CoreTests.Equal("conforms", ordered.Status);
            CoreTests.Equal(false, VeilTraceMatching.ValidateWitness(graph, manifest, dependent, actions,
                new HashSet<string>(), ordered with { Witness = [ordered.Witness[1], ordered.Witness[0]] }));
            VeilTraceMatch limited = VeilTraceMatching.Search(graph, manifest, trace, actions,
                new HashSet<string>(), 5, 1);
            CoreTests.Equal("incomplete", limited.Status);
            CoreTests.Equal("product-state-budget", limited.IncompleteReason!);
            CoreTests.Equal(1, limited.QueuedStates);
            CoreTests.Equal(0, limited.Witness.Count);
            VeilTraceMatch deadline = VeilTraceMatching.Search(graph, manifest, trace, actions,
                new HashSet<string>(), 0, count + 1);
            CoreTests.Equal("incomplete", deadline.Status);
            CoreTests.Equal("deadline", deadline.IncompleteReason!);
        });

        test("Veil witness records hidden graph edges and checks causal predecessor order", () =>
        {
            VeilGraph graph = new([0], [Json("""{"level":0}"""), Json("""{"level":1}""")],
                [new(0, 1, Json("\"raise\"")), new(1, 0, Json("\"reset\""))]);
            EventBinding binding = new("demo", "demo::raise", "raise", 0, "commit",
                "transition", [new("demo::level", "level", "int")]) { Binding = "demo::raise" };
            InstrumentManifest manifest = new(Schema.Version, "hidden", [], [], [binding], "");
            TraceEvent First(long sequence, int observed, long[] predecessors) =>
                new(sequence, "demo", "demo::raise", "commit", "transition",
                    TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1),
                    new() { ["demo::level"] = TraceScalar.From(observed) }, 7, 1,
                    [], predecessors);
            TraceEnvelope trace = new(Schema.Version, "trace", "hidden", true, 2,
                "", "", "", [], [First(1, 1, []), First(2, 1, [1])], "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["raise"] = new("raise", "action", 0, 1),
                ["reset"] = new("reset", "action", 0, 1)
            };
            HashSet<string> hidden = ["reset"];
            VeilTraceMatch result = VeilTraceMatching.Search(graph, manifest, trace, actions, hidden, 5, 10);
            CoreTests.Equal("conforms", result.Status);
            CoreTests.Equal(true, result.Witness.Select(s => s.EventSequence)
                .SequenceEqual([1L, null, 2L]));
            CoreTests.Equal(1, result.Witness[1].EdgeIndex);
            CoreTests.Equal(true, VeilTraceMatching.ValidateWitness(graph, manifest, trace, actions, hidden, result));
            CoreTests.Equal(false, VeilTraceMatching.ValidateWitness(graph, manifest, trace, actions, hidden,
                result with { Witness = [result.Witness[2], result.Witness[1], result.Witness[0]] }));
        });

        test("Veil rejection frontier names mismatched argument and primitive view", () =>
        {
            VeilGraph argGraph = new([0], [Json("{}")],
                [new(0, 0, Json("""{"send":{"value":1}}"""))]);
            EventBinding argBinding = new("demo", "demo::send", "send", 1, "commit",
                "transition", [], ArgumentTypes: ["int"]) { Binding = "demo::send" };
            InstrumentManifest argManifest = new(Schema.Version, "argument", [], [], [argBinding], "");
            TraceEvent argEvent = new(1, "demo", "demo::send", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1), [],
                null, 1, [], [], Arguments: [TraceScalar.From(2)]);
            TraceEnvelope argTrace = new(Schema.Version, "trace", "argument", true, 1,
                "", "", "", [], [argEvent], "");
            Dictionary<string, VeilDeclaration> argActions = new() {
                ["send"] = new("send", "action", 0, 1, ["value"])
            };
            VeilTraceMatch argument = VeilTraceMatching.Search(argGraph, argManifest, argTrace,
                argActions, new HashSet<string>(), 5, 10);
            CoreTests.Equal("rejected", argument.Status);
            CoreTests.Equal("demo::send", argument.Frontier!.Binding);
            CoreTests.Equal("arguments-mismatch", argument.Frontier.Reason);
            CoreTests.Equal("value", argument.Frontier.Comparisons.Single().Location);
            CoreTests.Equal(2, argument.Frontier.Comparisons.Single().Captured.GetInt32());
            CoreTests.Equal(1, argument.Frontier.Comparisons.Single().Native.GetInt32());

            VeilGraph viewGraph = new([0], [Json("{}"), Json("{}")],
                [new(0, 1, Json("\"enter\""))],
                [Json("""{"demo::gate":{"count":0}}"""), Json("""{"demo::gate":{"count":1}}""")]);
            StateObservation state = new("demo::gate", "TlaLinkAdmissionGate", "gate",
                [new("count", "int")]);
            EventBinding viewBinding = new("demo", "demo::enter", "enter", 0, "commit",
                "transition", [], States: [state]) { Binding = "demo::enter" };
            InstrumentManifest viewManifest = new(Schema.Version, "view", [], [], [viewBinding], "");
            TraceEvent viewEvent = new(1, "demo", "demo::enter", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1), [],
                null, 1, [], [], States: new() {
                    ["demo::gate"] = new() { ["count"] = TraceScalar.From(2) }
                });
            TraceEnvelope viewTrace = new(Schema.Version, "trace", "view", true, 1,
                "", "", "", [], [viewEvent], "");
            Dictionary<string, VeilDeclaration> viewActions = new() {
                ["enter"] = new("enter", "action", 0, 1)
            };
            VeilTraceMatch view = VeilTraceMatching.Search(viewGraph, viewManifest, viewTrace,
                viewActions, new HashSet<string>(), 5, 10);
            CoreTests.Equal("rejected", view.Status);
            CoreTests.Equal("demo::enter", view.Frontier!.Binding);
            CoreTests.Equal("primitive-view-mismatch", view.Frontier.Reason);
            CoreTests.Equal("demo::gate.count", view.Frontier.Comparisons.Single().Location);
            CoreTests.Equal(2, view.Frontier.Comparisons.Single().Captured.GetInt32());
            CoreTests.Equal(1, view.Frontier.Comparisons.Single().Native.GetInt32());
        });

        test("Veil diagnostic frontier bounds consumed event details and reports omissions", () =>
        {
            const int count = 70;
            VeilGraph graph = new([0], [Json("{}")], [new(0, 0, Json("\"tick\""))]);
            InstrumentManifest manifest = new(Schema.Version, "frontier", [], [],
                [new("demo", "demo::tick", "tick", 0, "commit", "transition", [])
                    { Binding = "demo::tick" },
                 new("demo", "demo::missing", "missing", 0, "commit", "transition", [])
                    { Binding = "demo::missing" }], "");
            TraceEvent[] events = Enumerable.Range(1, count).Select(i => new TraceEvent(i, "demo",
                i == count ? "demo::missing" : "demo::tick", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1), [],
                null, 1, [], i == 1 ? [] : [i - 1L])).ToArray();
            TraceEnvelope trace = new(Schema.Version, "trace", "frontier", true, count,
                "", "", "", [], events, "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["tick"] = new("tick", "action", 0, 1),
                ["missing"] = new("missing", "action", 0, 1)
            };
            VeilTraceMatch result = VeilTraceMatching.Search(graph, manifest, trace, actions,
                new HashSet<string>(), 5, count + 1);
            CoreTests.Equal("rejected", result.Status);
            CoreTests.Equal("demo::missing", result.Frontier!.Binding);
            CoreTests.Equal("action-unavailable", result.Frontier.Reason);
            CoreTests.Equal(64, result.Frontier.ConsumedEvents.Count);
            CoreTests.Equal(5, result.Frontier.OmittedConsumedEvents);
            CoreTests.Equal(70L, result.Frontier.ReadyEvent);
        });

        test("Veil command summary bounds witness steps and reports omissions", () =>
        {
            List<VeilWitnessStep> steps = Enumerable.Range(0, 40)
                .Select(i => new VeilWitnessStep(i, i + 1, i, i + 1)).ToList();
            VeilTraceResult result = new(Schema.Version, "veil-trace-result", "conforms",
                "veil-finite-causal-trace", "output", "config", "hash", 60, "model",
                "manifest", "trace", "execution", 40, 41, [], [], [], new(), new(), [], "boundary")
            {
                Matching = new("conforms", 41, 41, 1000, steps, null, null)
            };
            var summary = (VeilTraceSummary)CommandSummary.Create(result,
                new CliOptions(["veil", "validate-trace"]));
            CoreTests.Equal(32, summary.Matching!.Witness.Count);
            CoreTests.Equal(8, summary.Matching.OmittedWitnessSteps);
            CoreTests.Equal(41, summary.Matching.ExploredStates);
        });
    }
}
