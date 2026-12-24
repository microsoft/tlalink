using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using TlaLink.Runtime;

namespace TlaLink.Tests;

internal static class VeilTraceTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    internal static void RegisterCore(Action<string, Action> test)
    {
        test("Veil witness preserves one causal state trajectory with explicit hidden actions", () =>
        {
            VeilGraph graph = new([0], [Json("""{"level":0}"""), Json("""{"level":1}"""), Json("""{"level":2}""")],
                [new(0, 1, Json("\"advance\"")), new(1, 2, Json("\"advance\"")),
                 new(2, 0, Json("\"reset\""))]);
            EventBinding binding = new("counter", "counter::advance", "advance", 0, "commit", "transition",
                [new("counter::level", "level", "int")]) { Binding = "counter::advance" };
            InstrumentManifest manifest = new(Schema.Version, "test", [], [], [binding], "test");
            TraceEvent Event(long sequence, long observed) => new(sequence, "counter", "counter::advance",
                "commit", "transition", TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1),
                new() { ["counter::level"] = TraceScalar.From(observed) }, 7, 1, [],
                sequence == 1 ? [] : [sequence - 1]);
            TraceEnvelope trace = new(Schema.Version, "trace", "test", true, 3, "", "", "", [],
                [Event(1, 1), Event(2, 2), Event(3, 1)], "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["advance"] = new("advance", "action", 0, 1),
                ["reset"] = new("reset", "action", 0, 1)
            };
            CoreTests.Equal(true, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string> { "reset" }, 5));
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string>(), 5));
            var invalid = trace with { Events = [Event(1, 1), Event(2, 2), Event(3, 2)] };
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest, invalid, actions,
                new HashSet<string> { "reset" }, 5));
            try
            {
                _ = VeilTraceMatching.Match(graph, manifest,
                    trace with { Events = [Event(1, 1), Event(2, 2) with { Predecessors = [] }, Event(3, 1)] },
                    actions, new HashSet<string> { "reset" }, 5);
                throw new InvalidOperationException("Missing managed-thread predecessor was accepted.");
            }
            catch (InputException error) when (error.Message.Contains("predecessors", StringComparison.Ordinal))
            {
            }
            try
            {
                _ = VeilTraceMatching.Match(graph, manifest,
                    trace with { Events = [Event(1, 1) with { States = new() }, Event(2, 2), Event(3, 1)] },
                    actions, new HashSet<string> { "reset" }, 5);
                throw new InvalidOperationException("Unimplemented primitive snapshots were ignored.");
            }
            catch (InputException error) when (error.Message.Contains("snapshot", StringComparison.Ordinal))
            {
            }
        });

        test("Veil action parameters compare native names with typed recorded arguments", () =>
        {
            VeilGraph graph = new([0], [Json("""{"level":0}"""), Json("""{"level":1}""")],
                [new(0, 1, Json("""{"advance":{"delta":1}}"""))]);
            EventBinding binding = new("counter", "counter::advance", "advance", 1, "commit", "transition",
                [new("counter::level", "level", "int")], ArgumentTypes: ["int"]) { Binding = "counter::advance" };
            InstrumentManifest manifest = new(Schema.Version, "args", [], [], [binding], "");
            TraceEvent e = new(1, "counter", "counter::advance", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1),
                new() { ["counter::level"] = TraceScalar.From(1) }, 3, 1, [], [],
                Arguments: [TraceScalar.From(1)]);
            TraceEnvelope trace = new(Schema.Version, "trace", "args", true, 1, "", "", "", [], [e], "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["advance"] = new("advance", "action", 0, 1, ["delta"])
            };
            CoreTests.Equal(true, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string>(), 5));
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest,
                trace with { Events = [e with { Arguments = [TraceScalar.From(2)] }] },
                actions, new HashSet<string>(), 5));
        });
        test("Veil stutter capture requires an enabled native self-loop", () =>
        {
            VeilGraph graph = new([0], [Json("""{"level":0}"""), Json("""{"level":1}""")],
                [new(0, 1, Json("\"advance\"")), new(1, 1, Json("\"atLimit\""))]);
            EventBinding binding = new("counter", "counter::limit", "atLimit", 0, "invoke", "stutter",
                [new("counter::level", "level", "int")]) { Binding = "counter::limit" };
            InstrumentManifest manifest = new(Schema.Version, "stutter", [], [], [binding], "");
            TraceEvent e = new(1, "counter", "counter::limit", "invoke", "stutter",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1),
                new() { ["counter::level"] = TraceScalar.From(0) }, 3, 1, [], []);
            TraceEnvelope trace = new(Schema.Version, "trace", "stutter", true, 1, "", "", "", [], [e], "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["advance"] = new("advance", "action", 0, 1),
                ["atLimit"] = new("atLimit", "action", 0, 1)
            };
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string>(), 5));
            CoreTests.Equal(true, VeilTraceMatching.Match(graph with { Initials = [1] }, manifest,
                trace with { Events = [e with {
                    Observations = new() { ["counter::level"] = TraceScalar.From(1) }
                }] }, actions, new HashSet<string>(), 5));
        });
        test("Veil matching explores causal event order rather than recorder sequence", () =>
        {
            VeilGraph graph = new([0], [Json("""{"phase":0}"""), Json("""{"phase":1}"""), Json("""{"phase":2}""")],
                [new(0, 1, Json("\"first\"")), new(1, 2, Json("\"second\""))]);
            InstrumentManifest manifest = new(Schema.Version, "parallel", [], [],
                [new("counter", "counter::first", "first", 0, "commit", "transition", [])
                    { Binding = "counter::first" },
                 new("counter", "counter::second", "second", 0, "commit", "transition", [])
                    { Binding = "counter::second" }], "");
            TraceEvent Event(long sequence, string action, int lane) =>
                new(sequence, "counter", "counter::" + action, "commit", "transition",
                    TraceScalar.From(1), TraceScalar.From(lane), TraceScalar.From(lane),
                    [], null, lane, [], []);
            TraceEnvelope trace = new(Schema.Version, "trace", "parallel", true, 2, "", "", "", [],
                [Event(1, "second", 1), Event(2, "first", 2)], "");
            Dictionary<string, VeilDeclaration> actions = new() {
                ["first"] = new("first", "action", 0, 1),
                ["second"] = new("second", "action", 0, 1)
            };
            CoreTests.Equal(true, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string>(), 5));
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest,
                trace with { Events = [Event(1, "second", 1), Event(2, "first", 1) with {
                    Operation = TraceScalar.From(1), Predecessors = [1]
                }] }, actions, new HashSet<string>(), 5));
        });
        test("Veil primitive snapshots compare typed native views and reject missing projections", () =>
        {
            VeilGraph graph = new([0], [Json("""{"gate":{"count":0}}"""), Json("""{"gate":{"count":1}}""")],
                [new(0, 1, Json("\"enter\""))],
                [Json("""{"gate::instance":{"count":0,"closed":false}}"""),
                 Json("""{"gate::instance":{"count":1,"closed":false}}""")]);
            var state = new StateObservation("gate::instance", "TlaLinkAdmissionGate", "gate",
                [new("count", "int"), new("closed", "bool")]);
            EventBinding binding = new("gate", "gate::enter", "enter", 0, "commit", "transition", [],
                States: [state]) { Binding = "gate::enter" };
            InstrumentManifest manifest = new(Schema.Version, "primitive", [], [], [binding], "");
            TraceEvent e = new(1, "gate", "gate::enter", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1), [], null, 1, [], [],
                States: new() {
                    ["gate::instance"] = new() {
                        ["count"] = TraceScalar.From(1), ["closed"] = TraceScalar.From(false)
                    }
                });
            TraceEnvelope trace = new(Schema.Version, "trace", "primitive", true, 1, "", "", "", [], [e], "");
            Dictionary<string, VeilDeclaration> actions = new() { ["enter"] = new("enter", "action", 0, 1) };
            CoreTests.Equal(true, VeilTraceMatching.Match(graph, manifest, trace, actions,
                new HashSet<string>(), 5));
            CoreTests.Equal(false, VeilTraceMatching.Match(graph, manifest,
                trace with { Events = [e with { States = new() {
                    ["gate::instance"] = new() {
                        ["count"] = TraceScalar.From(2), ["closed"] = TraceScalar.From(false)
                    }
                } }] }, actions, new HashSet<string>(), 5));
            try
            {
                _ = VeilTraceMatching.Match(graph, manifest,
                    trace with { Events = [e with { States = new() {
                        ["gate::instance"] = new() {
                            ["count"] = TraceScalar.From(1), ["closed"] = TraceScalar.From(0)
                        }
                    } }] }, actions, new HashSet<string>(), 5);
                throw new InvalidOperationException("A Boolean primitive snapshot accepted an integer.");
            }
            catch (InputException error) when (error.Message.Contains("typed state mapping", StringComparison.Ordinal))
            {
            }
            try
            {
                _ = VeilTraceMatching.Match(graph with { Views = null }, manifest, trace, actions,
                    new HashSet<string>(), 5);
                throw new InvalidOperationException("Missing native views were silently accepted.");
            }
            catch (InputException error) when (error.Message.Contains("native views", StringComparison.Ordinal))
            {
            }
        });
    }

    internal static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        string original = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
        string directory = Path.Combine(work, "veil-trace");
        Directory.CreateDirectory(directory);
        foreach (string file in Directory.GetFiles(original))
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        string project = Path.Combine(directory, "tlalink.project.json");
        test("Veil project records C# execution and accepts archived causal evidence", () =>
        {
            CoreTests.Equal(0, TestCli.Run(["project", "check", "--project", project, "--scenario", "counter"]).Code);
            string run = Path.Combine(directory, "accepted");
            var execution = TestCli.Run(["project", "run", "--project", project, "--scenario", "counter", "--output", run]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            string result = Path.Combine(run, "record", "engine", "result.json");
            CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result", result]).Code);
            CoreTests.Equal(0, TestCli.Run(["project", "accept", "--project", project, "--run", run]).Code);
            VeilTraceResult recorded = ProjectInputs.Read<VeilTraceResult>(result);
            string budgetOutput = Path.Combine(directory, "budget");
            var exhausted = TestCli.Run(["veil", "validate-trace", "--annotation-version", "4",
                "--config", Path.Combine(directory, "counter-budget.json"),
                "--manifest", recorded.Manifest, "--trace", recorded.Trace,
                "--execution", recorded.Execution, "--output", budgetOutput, "--timeout", "120"]);
            CoreTests.Equal(2, exhausted.Code);
            VeilTraceResult limited = ProjectInputs.Read<VeilTraceResult>(
                Path.Combine(budgetOutput, "result.json"));
            CoreTests.Equal("incomplete", limited.Status);
            var archivedBudget = TestCli.Run(["veil", "read-trace", "--result",
                Path.Combine(budgetOutput, "result.json"), "--current", "true"]);
            CoreTests.Equal(2, archivedBudget.Code);
            using (JsonDocument inspected = JsonDocument.Parse(archivedBudget.Json))
            {
                CoreTests.Equal("consistent", inspected.RootElement.GetProperty("archive_status").GetString()!);
                CoreTests.Equal("incomplete", inspected.RootElement.GetProperty("semantic_status").GetString()!);
            }
            JsonObject altered = JsonNode.Parse(File.ReadAllText(result))!.AsObject();
            altered["observed_bindings"] = new JsonArray();
            string forged = Path.Combine(run, "record", "engine", "forged.json");
            File.WriteAllText(forged, altered.ToJsonString());
            CoreTests.Equal(1, TestCli.Run(["veil", "read-trace", "--result", forged]).Code);
            string graph = Path.Combine(run, "record", "engine", "graph.json");
            string originalGraph = File.ReadAllText(graph), originalResult = File.ReadAllText(result);
            try
            {
                JsonObject changed = JsonNode.Parse(originalGraph)!.AsObject();
                changed["transitions"]!.AsArray().RemoveAt(1);
                File.WriteAllText(graph, changed.ToJsonString());
                JsonObject resealed = JsonNode.Parse(originalResult)!.AsObject();
                resealed["artifacts"]!["graph.json"] = Files.Hash(graph);
                File.WriteAllText(result, resealed.ToJsonString());
                using var inspected = JsonDocument.Parse(TestCli.Run(["veil", "read-trace", "--result", result]).Json);
                CoreTests.Equal("inconsistent", inspected.RootElement.GetProperty("semantic_status").GetString()!);
            }
            finally
            {
                File.WriteAllText(graph, originalGraph);
                File.WriteAllText(result, originalResult);
            }
        });
        test("Veil native trace rejects a model missing a recorded C# transition", () =>
        {
            string control = Path.Combine(work, "veil-trace-rejection");
            Directory.CreateDirectory(control);
            foreach (string file in Directory.GetFiles(original))
                File.Copy(file, Path.Combine(control, Path.GetFileName(file)));
            string model = Path.Combine(control, "Counter.lean");
            File.WriteAllText(model, File.ReadAllText(model).Replace("require level < 3",
                "require level < 2", StringComparison.Ordinal));
            string scopedProject = Path.Combine(control, "tlalink.project.json");
            string run = Path.Combine(control, "rejected");
            var execution = TestCli.Run(["project", "run", "--project", scopedProject, "--scenario", "counter",
                "--output", run]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            using var evidence = JsonDocument.Parse(File.ReadAllText(Path.Combine(run, "record", "engine", "result.json")));
            CoreTests.Equal("rejected", evidence.RootElement.GetProperty("status").GetString()!);
            CoreTests.Equal("not-established", evidence.RootElement.GetProperty("claim").GetString()!);
            CoreTests.Equal(ErrorCode.TraceRejected.Id(),
                evidence.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString()!);
            CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result",
                Path.Combine(run, "record", "engine", "result.json")]).Code);
            using var acceptance = JsonDocument.Parse(TestCli.Run(["project", "accept", "--project", scopedProject,
                "--run", run]).Json);
            CoreTests.Equal("not-accepted", acceptance.RootElement.GetProperty("acceptance_status").GetString()!);
        });
        test("Veil native primitive views match captured C# state mappings", () =>
            RunAdmission(root, work, "gate-trace-execution", "conforms"));
        test("Veil native primitive views reject a wrong model state transition", () =>
            RunAdmission(root, work, "gate-trace-wrong", "rejected"));
        test("Veil two-worker overlap records causal gate execution and rejects a named wrong model", () =>
            RunGateOverlap(root, work));
        test("Veil fault-before-disposal and clean abort retain distinct recorded paths", () =>
            RunLifetimeControls(root, work));
        test("Veil causal trace pins an explicit imported Lean helper and detects helper drift", () =>
            RunImported(root, work));
    }

    private static void RunGateOverlap(string root, string work)
    {
        string directory = Path.Combine(work, "veil-gate-overlap");
        Directory.CreateDirectory(directory);
        string owned = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
        foreach (string file in new[] { "GateOverlapHost.cs", "GateOverlap.lean", "GateOverlapWrong.lean",
            "gate-overlap-scope.json", "gate-overlap-wrong-scope.json", "gate-overlap.json",
            "gate-overlap-wrong.json", "gate-overlap.project.json", "gate-overlap-requirements.json",
            "gate-overlap-wrong.project.json", "gate-overlap-wrong-requirements.json",
            "overlap-primitive.json", "wrong-overlap-primitive.json", "gate-overlap-check.json",
            "gate-overlap-wrong-check.json" })
            File.Copy(Path.Combine(owned, file), Path.Combine(directory, file));
        string primitives = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives");
        foreach (string file in new[] { "PermitGate.cs", "GateClient.cs", "primitive.json" })
            File.Copy(Path.Combine(primitives, file), Path.Combine(directory, file));
        foreach (string scenario in new[] { "overlap", "wrong-model" })
        {
            string project = Path.Combine(directory, scenario == "overlap"
                ? "gate-overlap.project.json" : "gate-overlap-wrong.project.json");
            var preflight = TestCli.Run(["project", "check", "--project", project, "--scenario", scenario]);
            if (preflight.Code != 0) throw new InvalidOperationException(preflight.Json);
            string run = Path.Combine(directory, "run-" + scenario);
            var execution = TestCli.Run(["project", "run", "--project", project, "--scenario", scenario,
                "--output", run]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            string resultPath = Path.Combine(run, "record", "engine", "result.json");
            VeilTraceResult result = ProjectInputs.Read<VeilTraceResult>(resultPath);
            CoreTests.Equal(scenario == "overlap" ? "conforms" : "rejected", result.Status);
            CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result", resultPath]).Code);
            var acceptance = TestCli.Run(["project", "accept", "--project", project, "--run", run]);
            CoreTests.Equal(1, acceptance.Code);
            using (JsonDocument assessment = JsonDocument.Parse(acceptance.Json))
                CoreTests.Equal("not-accepted",
                    assessment.RootElement.GetProperty("acceptance_status").GetString()!);
            if (scenario == "wrong-model") continue;
            TraceEnvelope trace = TraceDocuments.Read(result.Trace);
            CoreTests.Equal(5, trace.Events.Length);
            CoreTests.Equal(2, trace.Events.Count(e => e.Step == "gate::enter"));
            CoreTests.Equal(2, trace.Events.Count(e => e.Step == "gate::exit"));
            CoreTests.Equal(1, trace.Events.Count(e => e.Step == "gate::close"));
            CoreTests.Equal(2, trace.Events.Where(e => e.Step == "gate::enter")
                .Select(e => e.Operation).Distinct().Count());
            CoreTests.Equal(true, trace.Events.Where(e => e.Step == "gate::enter")
                .Select(e => e.Thread).Distinct().Count() == 2);
            CoreTests.Equal(true, trace.Events.Where(e => e.Step == "gate::exit")
                .All(e => e.Predecessors.Length > 0));
            VeilTraceMatch match = result.Matching
                ?? throw new InvalidOperationException("No typed witness was archived.");
            CoreTests.Equal("conforms", match.Status);
            long[] order = match.Witness.Where(step => step.EventSequence.HasValue)
                .Select(step => step.EventSequence!.Value).ToArray();
            CoreTests.Equal(trace.Events.Length, order.Length);
            CoreTests.Equal(trace.Events.Length, order.Distinct().Count());
            foreach (TraceEvent e in trace.Events)
                foreach (long predecessor in e.Predecessors)
                    CoreTests.Equal(true, Array.IndexOf(order, predecessor) >= 0 &&
                        Array.IndexOf(order, predecessor) < Array.IndexOf(order, e.Sequence));
        }
    }

    private static void RunLifetimeControls(string root, string work)
    {
        string directory = Path.Combine(work, "veil-lifetime-controls");
        Directory.CreateDirectory(directory);
        string owned = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
        foreach (string file in new[] { "LifetimeSubject.cs", "FaultLifetimeHost.cs",
            "CleanLifetimeHost.cs", "FaultLifetime.lean", "CleanLifetime.lean",
            "fault-lifetime-scope.json", "clean-lifetime-scope.json", "fault-lifetime.json",
            "clean-lifetime.json", "lifetime.project.json", "lifetime-requirements.json" })
            File.Copy(Path.Combine(owned, file), Path.Combine(directory, file));
        string project = Path.Combine(directory, "lifetime.project.json");
        foreach (string scenario in new[] { "fault-before-disposal", "clean-disposal" })
        {
            var preflight = TestCli.Run(["project", "check", "--project", project, "--scenario", scenario]);
            if (preflight.Code != 0) throw new InvalidOperationException(preflight.Json);
            string run = Path.Combine(directory, "run-" + scenario);
            var execution = TestCli.Run(["project", "run", "--project", project, "--scenario", scenario,
                "--output", run]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            string receipt = Path.Combine(run, "record", "engine", "result.json");
            VeilTraceResult result = ProjectInputs.Read<VeilTraceResult>(receipt);
            CoreTests.Equal("conforms", result.Status);
            CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result", receipt]).Code);
            var acceptance = TestCli.Run(["project", "accept", "--project", project, "--run", run]);
            if (acceptance.Code != 0) throw new InvalidOperationException(acceptance.Json);
            TraceEnvelope trace = TraceDocuments.Read(result.Trace);
            string[] steps = trace.Events.Select(e => e.Step).ToArray();
            CoreTests.Equal(true, steps.SequenceEqual(scenario == "fault-before-disposal"
                ? ["fault::throw", "fault::dispose", "fault::late"]
                : ["clean::dispose", "clean::abort"]));
            CoreTests.Equal(true, trace.Events.All(e =>
                e.Operation.Kind == JsonValueKind.Number && e.Operation.Integer == 1));
            if (scenario == "fault-before-disposal")
            {
                TraceEvent fault = trace.Events[0], cleanup = trace.Events[1], late = trace.Events[2];
                CoreTests.Equal(true, fault.Sequence < cleanup.Sequence);
                CoreTests.Equal(true, cleanup.Thread != late.Thread);
                CoreTests.Equal(true, late.Causes.Contains(cleanup.Sequence));
                CoreTests.Equal(true, late.Predecessors.Contains(cleanup.Sequence));
                VeilTraceMatch match = result.Matching
                    ?? throw new InvalidOperationException("The late consumer lacks a recorded witness.");
                long[] order = match.Witness.Where(step => step.EventSequence.HasValue)
                    .Select(step => step.EventSequence!.Value).ToArray();
                CoreTests.Equal(true, Array.IndexOf(order, cleanup.Sequence) >= 0 &&
                    Array.IndexOf(order, cleanup.Sequence) < Array.IndexOf(order, late.Sequence));
            }
            else
                CoreTests.Equal(true, trace.Events[^1].Arguments is [var aborted] &&
                    aborted.Kind == JsonValueKind.True && aborted.Boolean);
        }
    }

    private static void RunAdmission(string root, string work, string name, string expected)
    {
        string fixtures = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives");
        string directory = Path.Combine(work, name);
        Directory.CreateDirectory(directory);
        foreach (string file in Directory.GetFiles(fixtures))
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        string owned = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
        foreach (string file in new[] { "GateTraceHost.cs", "WrongGateTrace.lean",
            "gate-trace-execution.json", "gate-trace-wrong.json", "scope-wrong-gate.json" })
            File.Copy(Path.Combine(owned, file), Path.Combine(directory, file));
        string config = Path.Combine(directory, name + ".json");
        string output = Path.Combine(directory, "instrumented");
        var instrument = TestCli.Run(["veil", "instrument", "--annotation-version", "4",
            "--config", config, "--output", output, "--timeout", "120"]);
        if (instrument.Code != 0) throw new InvalidOperationException(instrument.Json);
        string generated = Path.Combine(output, "generated");
        string binding = Path.Combine(generated, "bindings.json");
        InstrumentManifest manifest = Instrumentation.ReadManifest(binding);
        CoreTests.Equal(3, manifest.Events.Count);
        foreach (EventBinding e in manifest.Events)
        {
            CoreTests.Equal(1, e.States?.Count ?? 0);
            CoreTests.Equal(3, e.States![0].Fields.Count);
        }
        string project = CaptureProject(root, directory, generated, manifest);
        string trace = Path.Combine(directory, "trace.json"), execution = Path.Combine(directory, "execution");
        var run = TestCli.Run(["tla", "execute", "--manifest", binding, "--project", project,
            "--trace", trace, "--output", execution, "--timeout", "120"]);
        if (run.Code != 0) throw new InvalidOperationException(run.Json);
        TraceEnvelope captured = TraceDocuments.Read(trace);
        CoreTests.Equal(5, captured.Events.Length);
        CoreTests.Equal(true, captured.Events.All(e =>
            e.States?.TryGetValue("gate::instance", out Dictionary<string, TraceScalar>? values) == true &&
            values.Count == 3));
        string validation = Path.Combine(directory, "validation");
        var checkedResult = TestCli.Run(["veil", "validate-trace", "--annotation-version", "4",
            "--config", config, "--manifest", binding, "--trace", trace,
            "--execution", Path.Combine(execution, "execution.json"), "--output", validation,
            "--timeout", "120"]);
        if (checkedResult.Code != (expected == "rejected" ? 1 : 0))
            throw new InvalidOperationException(checkedResult.Json);
        VeilTraceResult result = ProjectInputs.Read<VeilTraceResult>(Path.Combine(validation, "result.json"));
        CoreTests.Equal(expected, result.Status);
        CoreTests.Equal(1, result.Views.Count);
        if (expected == "rejected")
            CoreTests.Equal(ErrorCode.TraceRejected.Id(), result.Diagnostics.Single().Code);
        string receipt = Path.Combine(validation, "result.json");
        CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result", receipt]).Code);
        if (expected == "conforms")
        {
            string graph = Path.Combine(validation, "graph.json");
            string originalGraph = File.ReadAllText(graph), originalReceipt = File.ReadAllText(receipt);
            try
            {
                JsonObject altered = JsonNode.Parse(originalGraph)!.AsObject();
                altered["views"]![0]!["gate::instance"]!["count"] = "not-an-integer";
                File.WriteAllText(graph, altered.ToJsonString());
                JsonObject resealed = JsonNode.Parse(originalReceipt)!.AsObject();
                resealed["artifacts"]!["graph.json"] = Files.Hash(graph);
                File.WriteAllText(receipt, resealed.ToJsonString());
                using JsonDocument inspected = JsonDocument.Parse(TestCli.Run(["veil", "read-trace",
                    "--result", receipt]).Json);
                CoreTests.Equal("inconsistent",
                    inspected.RootElement.GetProperty("semantic_status").GetString()!);
            }
            finally
            {
                File.WriteAllText(graph, originalGraph);
                File.WriteAllText(receipt, originalReceipt);
            }
        }
    }

    private static void RunImported(string root, string work)
    {
        string directory = Path.Combine(work, "veil-trace-user-import");
        Directory.CreateDirectory(directory);
        string fixtures = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilTrace");
        foreach (string file in new[] { "Counter.cs", "CounterImported.lean", "CounterStep.lean",
            "counter-import-scope.json", "counter-import-trace.json" })
            File.Copy(Path.Combine(fixtures, file), Path.Combine(directory, file));
        string config = Path.Combine(directory, "counter-import-trace.json");
        string output = Path.Combine(directory, "instrumented");
        var instrument = TestCli.Run(["veil", "instrument", "--annotation-version", "4",
            "--config", config, "--output", output, "--timeout", "120"]);
        if (instrument.Code != 0) throw new InvalidOperationException(instrument.Json);
        string generated = Path.Combine(output, "generated");
        string binding = Path.Combine(generated, "bindings.json");
        InstrumentManifest manifest = Instrumentation.ReadManifest(binding);
        CoreTests.Equal(1, manifest.Events.Count);
        string project = CaptureProject(root, directory, generated, manifest);
        string trace = Path.Combine(directory, "trace.json"), execution = Path.Combine(directory, "execution");
        var run = TestCli.Run(["tla", "execute", "--manifest", binding, "--project", project,
            "--trace", trace, "--output", execution, "--timeout", "120"]);
        if (run.Code != 0) throw new InvalidOperationException(run.Json);
        TraceEnvelope captured = TraceDocuments.Read(trace);
        CoreTests.Equal(3, captured.Events.Length);
        CoreTests.Equal(true, captured.Events.All(e => e.Step == "counter::raise" &&
            e.Arguments is [var argument] && argument.Kind == JsonValueKind.Number &&
            argument.Integer == 1));
        string validation = Path.Combine(directory, "validation");
        var checkedResult = TestCli.Run(["veil", "validate-trace", "--annotation-version", "4",
            "--config", config, "--manifest", binding, "--trace", trace,
            "--execution", Path.Combine(execution, "execution.json"), "--output", validation,
            "--timeout", "120"]);
        if (checkedResult.Code != 0) throw new InvalidOperationException(checkedResult.Json);
        string receipt = Path.Combine(validation, "result.json");
        VeilTraceResult result = ProjectInputs.Read<VeilTraceResult>(receipt);
        CoreTests.Equal("conforms", result.Status);
        foreach (string artifact in new[] { "CounterStep.lean", "CounterStep.olean",
            "primitive-modules.txt", "kind-indexes.json", "module-audit.json" })
            CoreTests.Equal(true, result.Artifacts.ContainsKey(artifact));
        using (JsonDocument audit = JsonDocument.Parse(Files.Read(Path.Combine(validation, "module-audit.json"))))
            CoreTests.Equal("CounterStep", audit.RootElement[0].GetProperty("module").GetString()!);
        var archived = TestCli.Run(["veil", "read-trace", "--result", receipt, "--current", "true"]);
        if (archived.Code != 0) throw new InvalidOperationException(archived.Json);
        string helper = Path.Combine(directory, "CounterStep.lean");
        File.Copy(Path.Combine(fixtures, "CounterStepAltered.lean"), helper, true);
        var stale = TestCli.Run(["veil", "read-trace", "--result", receipt, "--current", "true"]);
        CoreTests.Equal(2, stale.Code);
        using (JsonDocument inspection = JsonDocument.Parse(stale.Json))
        {
            CoreTests.Equal("consistent", inspection.RootElement.GetProperty("archive_status").GetString()!);
            CoreTests.Equal("consistent", inspection.RootElement.GetProperty("semantic_status").GetString()!);
            CoreTests.Equal("stale", inspection.RootElement.GetProperty("current_applicability").GetString()!);
        }
        CoreTests.Equal(0, TestCli.Run(["veil", "read-trace", "--result", receipt,
            "--current", "false"]).Code);
    }

    private static string CaptureProject(string root, string directory, string generated, InstrumentManifest manifest)
    {
        XElement properties = new("PropertyGroup", new XElement("OutputType", "Exe"),
            new XElement("TargetFramework", "net10.0"), new XElement("LangVersion", "14"),
            new XElement("Nullable", "enable"), new XElement("AllowUnsafeBlocks", "true"),
            new XElement("EnableDefaultCompileItems", "false"));
        XElement compile = new("ItemGroup", manifest.GeneratedFiles.Keys.Where(p => Path.GetExtension(p) == ".cs")
            .Select(p => new XElement("Compile", new XAttribute("Include", p))));
        string project = Path.Combine(generated, "Capture.csproj");
        new XDocument(new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            properties, compile)).Save(project);
        TestCli.Restore(project, directory, Path.Combine(root, "NuGet.Config"));
        return project;
    }
}
