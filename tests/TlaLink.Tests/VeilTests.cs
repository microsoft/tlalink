using System.Text.Json;

namespace TlaLink.Tests;

internal static class VeilTests
{
    internal static void Register(Action<string, Action> test, string root, string work)
    {
        string examples = Path.Combine(root, "examples", "Veil");
        string fixtures = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "Veil");
        string Local(string file) => Path.Combine(work, file);
        foreach (string file in Directory.GetFiles(examples).Where(f => Path.GetExtension(f) is ".cs" or ".lean" or ".json"))
            File.Copy(file, Local(Path.GetFileName(file)));

        static string Run(int expected, params string[] args)
        {
            var result = TestCli.Run(args);
            if (result.Code != expected) throw new InvalidOperationException(result.Json);
            return result.Json;
        }
        string[] Links(string name) => ["--annotation-version", "4", "--scope", Local(name + "-scope.json"),
            "--target", name, "--source", Local(name == "lamp" ? "Lamp.cs" : "Gate.cs"), "--timeout", "120"];
        string Prove(string name, string output, int code = 0) =>
            Run(code, "veil", "check", "--annotation-version", "4", "--config", Local(name + ".json"),
                "--output", Local(output), "--timeout", "120", "--format", "summary");

        test("Veil keeps safety exploration, temporal search and temporal proof distinct", () =>
        {
            foreach (string mode in new[] { "check", "temporal", "proof" })
            {
                using var packet = JsonDocument.Parse(Prove("lamp-" + mode, mode));
                var result = packet.RootElement;
                if (mode == "proof")
                {
                    CoreTests.Equal(7, result.GetProperty("proof_count").GetInt32());
                    CoreTests.Equal("veil-temporal-theorem", result.GetProperty("claim").GetString()!);
                }
                else
                {
                    var search = result.GetProperty("search");
                    CoreTests.Equal(true, search.GetProperty("explored_states").GetInt64() > 0);
                    if (mode == "temporal") CoreTests.Equal(1, search.GetProperty("properties_checked").GetInt32());
                    else CoreTests.Equal("veil-finite-safety-deadlock", result.GetProperty("claim").GetString()!);
                }
                Run(0, "veil", "read", "--result", Local(Path.Combine(mode, "result.json")));
            }
        });
        test("Compiled Veil searches retain finite and temporal claims", () =>
        {
            foreach (string name in new[] { "lamp-compiled", "lamp-temporal-compiled" })
            {
                using var packet = JsonDocument.Parse(Prove(name, name));
                CoreTests.Equal("passed", packet.RootElement.GetProperty("status").GetString()!);
                CoreTests.Equal(4L, packet.RootElement.GetProperty("search").GetProperty("explored_states").GetInt64());
                CoreTests.Equal("atLimit", packet.RootElement.GetProperty("unlinked_actions")[0].GetString()!);
                Run(0, "veil", "read", "--result", Local(Path.Combine(name, "result.json")), "--current", "true");
            }
            string original = Local(Path.Combine("lamp-compiled", "result.json"));
            var changed = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(original))!;
            changed["unlinked_actions"] = new System.Text.Json.Nodes.JsonArray();
            string tampered = Local(Path.Combine("lamp-compiled", "altered-links.json"));
            File.WriteAllText(tampered, changed.ToJsonString());
            using var inspection = JsonDocument.Parse(Run(1, "veil", "read", "--result", tampered));
            CoreTests.Equal("inconsistent", inspection.RootElement.GetProperty("semantic_status").GetString()!);
        });
        test("Veil finite pass requires completed native exhaustion", () =>
        {
            var analysis = new VeilAnalysis(Schema.Version, "veil-analysis", "scope", "lamp",
                ["Lamp.cs"], "Lamp", ["bounded"], Mode: "model-check");
            string native = Local("bounded-search.json");
            File.WriteAllText(native,
                """{"result":"no_violation_found","explored_states":4,"termination_reason":{"kind":"early_termination","condition":{"kind":"reached_depth_bound","depth":3}}}""");
            try
            {
                _ = VeilChecks.Read(analysis, native);
                throw new InvalidOperationException("A depth-bounded result was accepted as exhaustion.");
            }
            catch (InputException error) when (error.Message.Contains("Incomplete", StringComparison.Ordinal))
            {
            }
        });
        test("Veil inductive diagnostics preserve native theorem-generation failures", () =>
        {
            string detail = VeilBackend.FailureDetail("inductive", [
                "Failed to build counterexample; exception: application type mismatch",
                "Model.lean:10:0: error(lean.unknownIdentifier): Unknown constant `Demo.initializer_safe`"
            ], "Model.lean:10:0: error(lean.unknownIdentifier): Unknown constant `Demo.initializer_safe`")!;
            CoreTests.True(detail.Contains("theorem generation failed", StringComparison.Ordinal));
            CoreTests.True(detail.Contains("missing-theorem diagnostic is secondary", StringComparison.Ordinal));
            CoreTests.True(!detail.Contains("property is not inductive", StringComparison.Ordinal));
        });
        test("Veil model-check reports a missing termination clause directly", () =>
        {
            File.Copy(Path.Combine(examples, "Lamp.cs"), Local("Lamp.cs"), true);
            string model = File.ReadAllText(Path.Combine(examples, "Lamp.lean"))
                .Replace("termination [full] level = 3\n", "", StringComparison.Ordinal);
            File.WriteAllText(Local("Lamp.lean"), model);
            string incomplete = Prove("lamp-check", "missing-termination", 2);
            CoreTests.Equal(true, incomplete.Contains(
                "model-check requires exactly one explicit termination clause", StringComparison.Ordinal));
        });
        test("Veil gate links exclude accounting and prove three critical sections", () =>
        {
            string pairs = Run(0, ["links", "inspect", .. Links("gate"), "--section", "source",
                "--include-unlinked", "false", "--format", "text"]);
            CoreTests.Equal(true, pairs.Contains("lock (sync)") && !pairs.Contains("Interlocked"));
            using var proof = JsonDocument.Parse(Prove("gate", "gate-proof"));
            CoreTests.Equal(8, proof.RootElement.GetProperty("proof_count").GetInt32());
        });
        test("Veil narrow link survives bookkeeping; evidence goes stale and changed guard fails", () =>
        {
            using var proof = JsonDocument.Parse(Prove("lamp", "lamp-proof"));
            CoreTests.Equal(6, proof.RootElement.GetProperty("proof_count").GetInt32());
            string[] read = ["veil", "read", "--result", Local(Path.Combine("lamp-proof", "result.json")), "--current", "true"];
            Run(0, read);
            File.Copy(Path.Combine(fixtures, "Bookkeeping.cs"), Local("Lamp.cs"), true);
            Run(0, ["links", "check", .. Links("lamp")]);
            using var stale = JsonDocument.Parse(Run(2, read));
            CoreTests.Equal("stale", stale.RootElement.GetProperty("current_applicability").GetString()!);
            File.Copy(Path.Combine(fixtures, "OffByOne.cs"), Local("Lamp.cs"), true);
            var drift = TestCli.Run(["links", "check", .. Links("lamp")]);
            CoreTests.Equal(true, drift.Code != 0 && drift.Json.Contains("IfStatement"));
        });
        test("Veil counterexample preserves the action argument and detects altered replay inputs", () =>
        {
            File.Copy(Path.Combine(examples, "Lamp.cs"), Local("Lamp.cs"), true);
            File.Copy(Path.Combine(fixtures, "Jump.lean"), Local("Lamp.lean"), true);
            using var proof = JsonDocument.Parse(Prove("lamp-check", "jump", 1));
            var step = proof.RootElement.GetProperty("steps")[1];
            CoreTests.Equal("raiseLevel", step.GetProperty("action").GetString()!);
            CoreTests.Equal("lamp::raise", step.GetProperty("bindings")[0].GetString()!);
            var argument = step.GetProperty("arguments")[0];
            CoreTests.Equal("jump", argument.GetProperty("name").GetString()!);
            CoreTests.Equal(true, argument.GetProperty("value").GetBoolean());
            var path = Local(Path.Combine("jump", "result.json"));
            Run(0, "veil", "read", "--result", path);
            using var compiled = JsonDocument.Parse(Prove("lamp-compiled", "jump-compiled", 1));
            CoreTests.Equal("safety_failure", compiled.RootElement.GetProperty("search").GetProperty("violation").GetString()!);
            CoreTests.Equal("lamp::raise", compiled.RootElement.GetProperty("steps")[1].GetProperty("bindings")[0].GetString()!);
            Run(0, "veil", "read", "--result", Local(Path.Combine("jump-compiled", "result.json")));
            var altered = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            altered["steps"]![1]!["arguments"]![0]!["value"] = false;
            var copy = Local(Path.Combine("jump", "altered.json"));
            File.WriteAllText(copy, altered.ToJsonString());
            using var read = JsonDocument.Parse(Run(1, "veil", "read", "--result", copy));
            CoreTests.Equal("inconsistent", read.RootElement.GetProperty("semantic_status").GetString()!);
        });
        test("Veil off-by-one model resolves but lacks the preservation theorem", () =>
        {
            File.Copy(Path.Combine(fixtures, "OffByOne.cs"), Local("Lamp.cs"), true);
            File.Copy(Path.Combine(fixtures, "OffByOne.lean"), Local("Lamp.lean"), true);
            Run(0, ["links", "check", .. Links("lamp")]);
            string incomplete = Prove("lamp", "false-model", 2);
            CoreTests.Equal(true, incomplete.Contains("raiseLevel_bounded", StringComparison.Ordinal));
            CoreTests.Equal(true, incomplete.Contains("property is not inductive", StringComparison.Ordinal));
            CoreTests.Equal(true, File.ReadAllText(Local(Path.Combine("false-model", "inductive.log"))).Contains("raiseLevel_bounded"));
        });
    }
}
