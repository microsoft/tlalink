using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TlaLink.Tests;

internal static class VeilPrimitiveTests
{
    internal static void RegisterCore(Action<string, Action> test, string root)
    {
        test("Veil primitive instances attach to native state declarations", () =>
        {
            string file = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives", "GateModel.lean");
            string text = File.ReadAllText(file);
            NativeDeclarationSpan State(string content)
            {
                int start = content.IndexOf("individual gate : ", StringComparison.Ordinal);
                int end = content.IndexOf('\n', start);
                if (start < 0 || end < 0) throw new InvalidOperationException("Missing maintained state declaration.");
                return new(new("gate", "GateModel", "state", Files.At(file, content, start, end), content[start..end]),
                    start, end);
            }

            var instance = VeilPrimitiveInstances.Parse(file, text, [State(text)]).Single();
            CoreTests.Equal("gate::instance", instance.Instance.Id);
            CoreTests.Equal("F:VeilPrimitiveExample.GateClient.gate", instance.Instance.Field);
            string directory = Path.GetDirectoryName(file)!;
            CorrespondenceConfiguration scope = CorrespondenceInputs.Load(Path.Combine(directory, "scope.json"),
                new Dictionary<string, string>(FilePaths.Comparer));
            CSharpScope source = CSharpScope.Parse([Path.Combine(directory, "PermitGate.cs"),
                Path.Combine(directory, "GateClient.cs")], annotations: false);
            PrimitiveStateCapture? capture = PrimitiveStateCapture.LoadVeil(Path.Combine(directory, "scope.json"),
                scope, [instance], source);
            if (capture == null) throw new InvalidOperationException("Mapped Veil instance had no state capture.");
            CoreTests.Equal(1, capture.Instances.Count);
            var tree = source.Compilation.SyntaxTrees.Single(t =>
                FilePaths.Comparer.Equals(t.FilePath, Path.Combine(directory, "GateClient.cs")));
            var site = tree.GetRoot().DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Single(n => n.ToString().Contains("this.gate.TryEnter()", StringComparison.Ordinal));
            CoreTests.Equal(1, capture.Sites(site, source.Compilation.GetSemanticModel(tree)).Count);

            string changed = text.Replace("\"model\":\"gate\"", "\"model\":\"other\"", StringComparison.Ordinal);
            try
            {
                _ = VeilPrimitiveInstances.Parse(file, changed, [State(changed)]);
                throw new InvalidOperationException("Mismatched model state was accepted as a primitive instance.");
            }
            catch (InputException error) when (error.Code == ErrorCode.InvalidAttachment)
            {
            }
        });
    }

    internal static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        test("Veil explicit Lean imports are pinned and unexpected axioms block checking", () =>
        {
            string directory = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilImports");
            string positive = Path.Combine(work, "helper-import");
            var checkedModel = TestCli.Run(["veil", "check", "--annotation-version", "4", "--config",
                Path.Combine(directory, "check.json"), "--output", positive, "--timeout", "120"]);
            CoreTests.Equal(0, checkedModel.Code);
            CoreTests.Equal(0, TestCli.Run(["veil", "read", "--result",
                Path.Combine(positive, "result.json"), "--current", "true"]).Code);
            string proof = Path.Combine(work, "helper-proof");
            var verified = TestCli.Run(["veil", "check", "--annotation-version", "4", "--config",
                Path.Combine(directory, "check-proof.json"), "--output", proof, "--timeout", "120",
                "--format", "summary"]);
            CoreTests.Equal(0, verified.Code);
            using (var packet = System.Text.Json.JsonDocument.Parse(verified.Json))
                CoreTests.Equal(6, packet.RootElement.GetProperty("proof_count").GetInt32());
            CoreTests.Equal(0, TestCli.Run(["veil", "read", "--result",
                Path.Combine(proof, "result.json"), "--current", "true"]).Code);
            var blocked = TestCli.Run(["veil", "check", "--annotation-version", "4", "--config",
                Path.Combine(directory, "check-bad.json"), "--output", Path.Combine(work, "bad-import"),
                "--timeout", "120"]);
            CoreTests.Equal(2, blocked.Code);
            CoreTests.Equal(true, blocked.Json.Contains("unexpected axiom", StringComparison.Ordinal));
        });

        test("Veil temporal project retains its authored fairness assumption", () =>
        {
            string directory = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilImports");
            string project = Path.Combine(directory, "temporal-project.json");
            string output = Path.Combine(work, "temporal-project");
            var run = TestCli.Run(["project", "run", "--project", project, "--scenario", "saturation",
                "--output", output, "--format", "summary"]);
            CoreTests.Equal(0, run.Code);
            var accepted = TestCli.Run(["project", "accept", "--project", project, "--run", output,
                "--format", "summary"]);
            CoreTests.Equal(0, accepted.Code);
            using var packet = System.Text.Json.JsonDocument.Parse(accepted.Json);
            CoreTests.Equal("accepted", packet.RootElement.GetProperty("acceptance_status").GetString()!);
            CoreTests.Equal("No idle transition before saturation; each enabled step raises the level.",
                packet.RootElement.GetProperty("assumptions")[0].GetProperty("fairness")[0]
                    .GetProperty("assumption").GetString()!);
        });

        test("Veil primitive model and named signal mutant retain distinct native evidence", () =>
        {
            string directory = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives");
            string Check(string config, string output, int expected)
            {
                var result = TestCli.Run(["veil", "check", "--annotation-version", "4", "--config",
                    Path.Combine(directory, config), "--output", Path.Combine(work, output),
                    "--timeout", "120", "--format", "summary"]);
                CoreTests.Equal(expected, result.Code);
                CoreTests.Equal(0, TestCli.Run(["veil", "read", "--result",
                    Path.Combine(work, output, "result.json"), "--current", "true"]).Code);
                return result.Json;
            }

            using var passed = System.Text.Json.JsonDocument.Parse(Check("gate-check.json", "gate-positive", 0));
            CoreTests.Equal(6L, passed.RootElement.GetProperty("search").GetProperty("explored_states").GetInt64());
            using var rejected = System.Text.Json.JsonDocument.Parse(Check("gate-early-signal.json", "gate-mutant", 1));
            CoreTests.Equal(true, rejected.RootElement.GetProperty("diagnostics").EnumerateArray()
                .Any(d => d.GetProperty("code").GetString() == "VL102"));
        });

        test("Veil indexed owner checks source sites but rejects unsupported trace identity", () =>
        {
            string directory = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives");
            var region = TestCli.Run(["synchronization", "check", "--scope",
                Path.Combine(directory, "scope-indexed.json"), "--timeout", "120", "--format", "summary"]);
            CoreTests.Equal(0, region.Code);
            using (var packet = System.Text.Json.JsonDocument.Parse(region.Json))
                CoreTests.Equal(3, packet.RootElement.GetProperty("region").GetProperty("coverage")
                    .GetProperty("bound").GetInt32());
            string Check(string config, string output, int expected)
            {
                var result = TestCli.Run(["veil", "check", "--annotation-version", "4", "--config",
                    Path.Combine(directory, config), "--output", Path.Combine(work, output),
                    "--timeout", "120", "--format", "summary"]);
                CoreTests.Equal(expected, result.Code);
                CoreTests.Equal(0, TestCli.Run(["veil", "read", "--result",
                    Path.Combine(work, output, "result.json"), "--current", "true"]).Code);
                return result.Json;
            }
            using var passed = System.Text.Json.JsonDocument.Parse(Check("gate-indexed.json", "indexed-gate", 0));
            CoreTests.Equal(36L, passed.RootElement.GetProperty("search").GetProperty("explored_states").GetInt64());
            using var rejected = System.Text.Json.JsonDocument.Parse(
                Check("gate-indexed-wrong.json", "indexed-wrong-gate", 1));
            CoreTests.Equal("safety_failure", rejected.RootElement.GetProperty("search")
                .GetProperty("violation").GetString()!);
            var trace = TestCli.Run(["veil", "instrument", "--annotation-version", "4", "--config",
                Path.Combine(directory, "gate-indexed-trace.json"), "--output",
                Path.Combine(work, "indexed-no-trace"), "--timeout", "120"]);
            CoreTests.Equal(2, trace.Code);
            CoreTests.Equal(true, trace.Json.Contains("no trace identity", StringComparison.Ordinal));
        });

        test("Veil primitive sites use native kind operators and reject a missing action", () =>
        {
            string directory = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives");
            string Run(string scope, int expected)
            {
                var result = TestCli.Run(["synchronization", "check", "--scope", Path.Combine(directory, scope),
                    "--timeout", "120", "--format", "summary"]);
                CoreTests.Equal(expected, result.Code);
                return result.Json;
            }

            using var passed = System.Text.Json.JsonDocument.Parse(Run("scope.json", 0));
            var region = passed.RootElement.GetProperty("region");
            CoreTests.Equal(3, region.GetProperty("coverage").GetProperty("bound").GetInt32());
            CoreTests.Equal("passed", region.GetProperty("status").GetString()!);
            using var rejected = System.Text.Json.JsonDocument.Parse(Run("scope-early-signal.json", 1));
            var diagnostics = rejected.RootElement.GetProperty("region").GetProperty("diagnostics");
            CoreTests.Equal(true, diagnostics.EnumerateArray().Any(d => d.GetProperty("code").GetString() == "SR109"));
        });

        test("Veil primitive project preflight needs no TLA JAR and keeps agent review pending", () =>
        {
            string project = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives", "project.json");
            var result = TestCli.Run(["project", "check", "--project", project, "--scenario", "gate-client", "--format", "summary"]);
            CoreTests.Equal(0, result.Code);
            using var packet = System.Text.Json.JsonDocument.Parse(result.Json);
            var summary = packet.RootElement;
            CoreTests.Equal("ready", summary.GetProperty("status").GetString()!);
            CoreTests.Equal("passed", summary.GetProperty("regions")[0].GetProperty("status").GetString()!);
            CoreTests.Equal("pending", summary.GetProperty("review_status")[0].GetProperty("status").GetString()!);
        });

        test("Veil primitive verification run does not approve its source inspection", () =>
        {
            string project = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives", "project.json");
            string output = Path.Combine(work, "gate-project");
            CoreTests.Equal(0, TestCli.Run(["project", "run", "--project", project, "--scenario", "gate-kind",
                "--output", output, "--format", "summary"]).Code);
            var accepted = TestCli.Run(["project", "accept", "--project", project, "--run", output, "--format", "summary"]);
            CoreTests.Equal(0, accepted.Code);
            using var packet = System.Text.Json.JsonDocument.Parse(accepted.Json);
            CoreTests.Equal("accepted", packet.RootElement.GetProperty("acceptance_status").GetString()!);
            CoreTests.Equal("pending", packet.RootElement.GetProperty("primitives")[0]
                .GetProperty("inspection_status").GetString()!);
        });

        test("Veil-only primitive inspection needs no TLA JAR and unlocks its caller", () =>
        {
            string directory = Path.Combine(work, "veil-primitive-review-" + Guid.NewGuid().ToString("N"));
            StageEvidenceTests.Copy(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives"), directory);
            string project = Path.Combine(directory, "project.json");
            string verification = Path.Combine(directory, "verification-run");
            CoreTests.Equal(0, TestCli.Run(["project", "run", "--project", project, "--scenario", "gate-kind",
                "--output", verification, "--format", "summary"]).Code);
            string receipt = Path.Combine(directory, "verification.acceptance.json");
            CoreTests.Equal(0, TestCli.Run(["project", "accept", "--project", project, "--run", verification,
                "--output", receipt, "--format", "summary"]).Code);
            CoreTests.Equal(0, TestCli.Run(["project", "review", "--project", project,
                "--obligation", "gate-inspection", "--origin", "agent", "--reviewer", "synthetic-test-agent",
                "--rationale", "Synthetic Veil-only primitive inspection.", "--evidence",
                Path.Combine(directory, "PermitGate.cs"), "--evidence", receipt, "--format", "summary"]).Code);
            string caller = Path.Combine(directory, "caller-run");
            CoreTests.Equal(0, TestCli.Run(["project", "run", "--project", project, "--scenario", "gate-client",
                "--output", caller, "--format", "summary"]).Code);
            CoreTests.Equal(0, TestCli.Run(["project", "accept", "--project", project, "--run", caller,
                "--format", "summary"]).Code);
        });

        test("primitive verification cannot require the inspection it establishes", () =>
        {
            string directory = Path.Combine(work, "veil-primitive-review-cycle-" + Guid.NewGuid().ToString("N"));
            StageEvidenceTests.Copy(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives"), directory);
            string requirements = Path.Combine(directory, "requirements.json");
            AcceptancePolicy policy = ProjectInputs.Read<AcceptancePolicy>(requirements);
            policy = policy with {
                Requirements = policy.Requirements.Select(requirement => requirement.Id == "gate-finite"
                    ? requirement with { Reviews = ["gate-inspection"] }
                    : requirement).ToList()
            };
            File.WriteAllText(requirements, System.Text.Json.JsonSerializer.Serialize(policy, ProjectInputs.Json));
            var result = TestCli.Run(["project", "check", "--project", Path.Combine(directory, "project.json"),
                "--scenario", "gate-kind", "--format", "summary"]);
            CoreTests.Equal(1, result.Code);
            CoreTests.True(result.Json.Contains("cannot require its own inspection", StringComparison.Ordinal));
        });

        test("ordinary Lean verification rejects sorries and audits named theorems", () =>
        {
            string directory = Directory.CreateDirectory(Path.Combine(work, "lean-verification")).FullName;
            File.WriteAllText(Path.Combine(directory, "Proof.lean"), """
                module
                public import Veil
                namespace Proof
                theorem answer : 40 + 2 = 42 := by decide
                end Proof
                """);
            string config = Path.Combine(directory, "proof.json");
            Files.WriteNew(config, new LeanVerificationAnalysis(Schema.Version, "lean-verification",
                ["Proof.lean"], "Proof", ["Proof.answer"]));
            LeanVerificationResult passed = LeanVerification.Run(config, Path.Combine(directory, "passed"), 120);
            CoreTests.Equal("passed", passed.Status);
            CoreTests.True(passed.Artifacts.ContainsKey("theorem-audit.log"));
            File.WriteAllText(Path.Combine(directory, "Proof.lean"), """
                module
                public import Veil
                namespace Proof
                theorem answer : 40 + 2 = 42 := by sorry
                end Proof
                """);
            LeanVerificationResult rejected = LeanVerification.Run(config, Path.Combine(directory, "rejected"), 120);
            CoreTests.Equal("incomplete", rejected.Status);
            File.WriteAllText(Path.Combine(directory, "Proof.lean"), """
                module
                public import Veil
                namespace Proof
                axiom untrusted : True
                theorem answer : True := untrusted
                end Proof
                """);
            LeanVerificationResult axiom = LeanVerification.Run(config, Path.Combine(directory, "axiom"), 120);
            CoreTests.Equal("rejected", axiom.Status);
            CoreTests.True(axiom.Diagnostics.Any(diagnostic => diagnostic.Is(ErrorCode.LeanUnexpectedAxiom)));
        });

        test("Veil primitive index rejects untrusted imported kind definitions", () =>
        {
            string module = Path.Combine(AppContext.BaseDirectory, "veil-primitives", "TlaLinkAdmissionGate.lean");
            var pins = new Dictionary<string, string>(FilePaths.Comparer);
            VeilKindIndex valid = VeilPrimitiveKinds.Index(module,
                ["initial", "tryEnterEnabled", "tryEnter", "exitEnabled", "exit", "close", "viewCount"], 120, pins);
            CoreTests.Equal("TlaLinkAdmissionGate", valid.Kind);
            CoreTests.Equal(true, valid.Operators.All(o => o.Axioms.Count == 0));

            string broken = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitives",
                "BrokenAdmissionGate.lean");
            try
            {
                _ = VeilPrimitiveKinds.Index(broken, ["initial", "exit"], 120, pins);
                throw new InvalidOperationException("A native kind with an extra axiom was accepted.");
            }
            catch (InputException error) when (error.Code == ErrorCode.InvalidWorkflowInput)
            {
            }
        });
    }
}
