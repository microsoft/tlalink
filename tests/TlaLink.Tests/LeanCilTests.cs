using System.Text.Json;
using System.Text.Json.Nodes;

namespace TlaLink.Tests;

public static class LeanCilTests
{
    public static void RegisterCore(Action<string, Action> test, string root, string work)
    {
        test("LeanCIL native closure formats reject unaudited interface assumptions", () =>
        {
            LeanCilClosure pinned = new(3, "assembly", "generated", "extractor", "entry", [], []);
            CoreTests.True(LeanCilBackend.SupportsClosure(pinned));
            LeanCilClosure current = pinned with { Schema = 4, InterfaceContracts = [],
                InterfaceAssumptions = new([], []) };
            string file = Path.Combine(work, "closure.json");
            File.WriteAllText(file, JsonSerializer.Serialize(current, LeanCilBackend.NativeJson));
            CoreTests.True(LeanCilBackend.SupportsClosure(LeanCilBackend.ReadNative<LeanCilClosure>(file)));
            CoreTests.True(!LeanCilBackend.SupportsClosure(pinned with { Schema = 4 }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(current with { Schema = 5 }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(current with {
                InterfaceAssumptions = new([new("I::Call()", "Spec.contract")], [])
            }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(current with {
                InterfaceAssumptions = new([], [new("Spec", "Spec.lean", "hash")])
            }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(current with {
                InterfaceContracts = [new(0, "identity", "I::Call()", "Spec.contract", "method", 0, false)]
            }));
            JsonObject unknown = JsonNode.Parse(Files.Read(file))!.AsObject();
            unknown["interfaceAssumptions"]!["futurePremise"] = true;
            File.WriteAllText(file, unknown.ToJsonString());
            CoreTests.ThrowsAny<JsonException>(() => LeanCilBackend.ReadNative<LeanCilClosure>(file));
            LeanCilClosure modeled = pinned with { Schema = 5, AssumedCalls = [],
                CallAssumptions = new([], [], []) };
            CoreTests.True(LeanCilBackend.SupportsClosure(modeled));
            LeanCilNativeAssumedCall effect = new(null, "assembly::Call()", "Call()", null,
                "effect", 0, false, false, true);
            CoreTests.True(!LeanCilBackend.SupportsClosure(modeled with { AssumedCalls = [effect] }));
            modeled = modeled with { ExternalEffects = new("effects.json", "digest", "explicit model"),
                AssumedCalls = [effect] };
            CoreTests.True(LeanCilBackend.SupportsClosure(modeled));
            CoreTests.True(LeanCilBackend.SupportsClosure(modeled with {
                AssumedCalls = [effect with { Slot = 0, HasThis = true }]
            }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(modeled with {
                AssumedCalls = [effect with { ContractConstant = "Spec.contract", ContractKind = "method" }]
            }));
            CoreTests.True(!LeanCilBackend.SupportsClosure(modeled with {
                CallAssumptions = new([], ["I::Call()"], [])
            }));
            File.WriteAllText(file, JsonSerializer.Serialize(modeled, LeanCilBackend.NativeJson));
            unknown = JsonNode.Parse(Files.Read(file))!.AsObject();
            unknown["callAssumptions"]!["futurePremise"] = true;
            File.WriteAllText(file, unknown.ToJsonString());
            CoreTests.ThrowsAny<JsonException>(() => LeanCilBackend.ReadNative<LeanCilClosure>(file));
        });
        test("LeanCIL axiom and entry audit rejects forbidden axioms and unrelated theorem targets", () =>
        {
            string proof = Files.Read(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "LeanCil", "Complete.lean"));
            LeanCilMethod method = new("rundown::complete", "LeanCilExample.RundownLeaf::Complete(uint)", [],
                "Complete.lean", "RundownProof.correctness", []);
            LeanCilNativeReceipt receipt = new(9, "assembly", "identity", method.Theorem, ["sorryAx"], "",
                [], "library", [], "'Extracted.translation_valid' depends on axioms: []");
            LeanCilAudit audit = new(method.Theorem, "True", 1, false, 14, 0, ["sorryAx"]);
            List<Issue> issues = LeanCilAxiomAudit.Validate(method, receipt, audit, proof, "identity", "assembly");
            CoreTests.True(issues.Any(i => i.Message.Contains("forbidden", StringComparison.Ordinal)));
            CoreTests.True(issues.Any(i => i.Message.Contains("selected extracted entry", StringComparison.Ordinal)));
        });
        test("LeanCIL native admission requires selected method and preserves instruction sites and call chains", () =>
        {
            string file = Path.Combine(work, "admission.json");
            File.WriteAllText(file, """
                {"schema":2,"assemblySha256":"assembly","extractorSha256":"tool","methods":["Gate::Enter()"],"entries":[
                  {"signature":"Gate::Enter()","typeArguments":[],"profile":"scalar","status":"blocked",
                   "method":"System.Boolean Gate::Enter()","reason":null,"reachableMethods":null,"blockers":["B1"]}],
                 "blockers":[{"id":"B1","construct":"Monitor.Enter","sites":[
                   {"method":"Gate::Enter()","ilOffset":12,"instruction":"call Monitor.Enter",
                    "source":"Gate.cs:10:1","message":"Unsupported external call"}],
                   "entries":[{"signature":"Gate::Enter()","profile":"scalar","chains":[[0]]}]}]}
                """);
            LeanCilAdmission admission = LeanCilBackend.ReadNative<LeanCilAdmission>(file);
            CoreTests.Equal(12, admission.Blockers.Single().Sites.Single().IlOffset);
            CoreTests.Equal("Gate::Enter()", LeanCilBackend.Blockers(admission).Single().Entries.Single().Chains.Single().Single());
            JsonObject malformed = JsonNode.Parse(Files.Read(file))!.AsObject();
            malformed.Remove("entries");
            File.WriteAllText(file, malformed.ToJsonString());
            CoreTests.ThrowsAny<JsonException>(() => LeanCilBackend.ReadNative<LeanCilAdmission>(file));
        });
        test("LeanCIL rejects canonical duplicate sources and null method entries before source inspection", () =>
        {
            string fixture = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "LeanCil");
            string source = Path.Combine(work, "Leaf.cs"), proof = Path.Combine(work, "Complete.lean");
            File.Copy(Path.Combine(fixture, "Leaf.cs"), source);
            File.Copy(Path.Combine(fixture, "Complete.lean"), proof);
            string assembly = Path.Combine(work, "fixture.dll"), scope = Path.Combine(work, "scope.json");
            File.WriteAllBytes(assembly, [0]);
            Files.WriteNew(scope, new CorrespondenceConfiguration(4, "correspondence-scope", 4,
                [new("rundown", "lean", [proof])]));
            ToolPin tool = new(assembly, Files.Hash(assembly));
            LeanCilAnalysis analysis = new(4, "leancil-verify", "fixture", assembly, "Release", "net11.0",
                new(tool, tool, tool, tool), [source], [], [], scope,
                [new("rundown::complete", "RundownLeaf::Complete(uint)", [], proof, "RundownProof.correctness", [])]);
            string duplicate = Path.Combine(work, "duplicate.json"), malformed = Path.Combine(work, "null-method.json");
            Files.WriteNew(duplicate, analysis with { Sources = [source, Path.Combine(work, ".", "Leaf.cs")] });
            CoreTests.ThrowsAny<InputException>(() => LeanCilBackend.Load(duplicate, new(FilePaths.Comparer)));
            JsonObject json = JsonSerializer.SerializeToNode(analysis, Files.Json)!.AsObject();
            json["methods"]![0] = null;
            File.WriteAllText(malformed, json.ToJsonString());
            CoreTests.ThrowsAny<InputException>(() => LeanCilBackend.Load(malformed, new(FilePaths.Comparer)));
        });
        test("LeanCIL external contract conclusions require an explicit effect selection", () =>
        {
            string proof = Files.Read(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures",
                "LeanCil", "Complete.lean"));
            LeanCilMethod method = new("rundown::complete", "RundownLeaf::Complete(uint)", [],
                "Complete.lean", "RundownProof.correctness", []);
            LeanCilNativeReceipt receipt = new(9, "assembly", "identity", method.Theorem, [], "",
                [], "library", [], "'Extracted.translation_valid' depends on axioms: []");
            LeanCilAudit audit = new(method.Theorem, "CIL.Safety.External.Ensures", 0, true, 14, 0, []);
            List<Issue> unselected = LeanCilAxiomAudit.Validate(method, receipt, audit, proof, "identity", "assembly");
            CoreTests.True(unselected.Any(issue => issue.Message.Contains(
                "selected extracted entry", StringComparison.Ordinal)));
            List<Issue> selected = LeanCilAxiomAudit.Validate(method, receipt, audit, proof, "identity", "assembly",
                externalEffects: true);
            CoreTests.True(!selected.Any(issue => issue.Message.Contains(
                "selected extracted entry", StringComparison.Ordinal)));
        });
    }

    public static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } path && File.Exists(path)
            ? FilePaths.Full(path) : throw new FileNotFoundException("Set " + name + " to the selected native tool.");
        ToolPin Pin(string name)
        {
            string path = Required(name);
            return new(path, Files.Hash(path));
        }
        LeanCilTools tools = new(Pin("TLALINK_DOTNET11"), Pin("TLALINK_LEANCIL"),
            Pin("TLALINK_LEAN"), Pin("TLALINK_LAKE"));
        string fixture = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "LeanCil");
        foreach (string file in new[] { "Leaf.cs", "ChangedLeaf.cs", "Leaf.csproj", "Complete.lean", "WrongComplete.lean",
            "Gate.lean", "Unrelated.lean", "Common.lean", "SharedComplete.lean",
            "ExternalCounter.cs", "ExternalRead.lean" })
            File.Copy(Path.Combine(fixture, file), Path.Combine(work, file));
        File.Copy(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitiveKinds", "PrimitiveClients.cs"),
            Path.Combine(work, "PrimitiveClients.cs"));
        ProjectWorkflow.Invoke(tools.Dotnet.Path, ["build", Path.Combine(work, "Leaf.csproj"),
            "-c", "Release", "--nologo"], work, 120, "build");
        string assembly = Path.Combine(work, "bin", "Release", "net11.0", "Leaf.dll");
        string Config(string proof, bool gate = false)
        {
            string scope = Path.Combine(work, Path.GetFileNameWithoutExtension(proof) + "-scope.json");
            Files.WriteNew(scope, new CorrespondenceConfiguration(4, "correspondence-scope", 4,
                [new("rundown", "lean", [proof])]));
            string config = Path.Combine(work, Path.GetFileNameWithoutExtension(proof) + ".json");
            Files.WriteNew(config, new LeanCilAnalysis(4, "leancil-verify", "rundown", assembly, "Release", "net11.0",
                tools, ["Leaf.cs", "PrimitiveClients.cs"], [], [], scope,
                [new(gate ? "rundown::enter" : "rundown::complete",
                    gate ? "VeilKindExample.RundownClient::TryEnter()" : "LeanCilExample.RundownLeaf::Complete(uint)",
                    [], proof, gate ? "RundownProof.gate" : "RundownProof.correctness",
                    proof == "SharedComplete.lean" ? ["Common.lean"] : [])],
                FrameworkSource: proof == "SharedComplete.lean" ? FrameworkSource() : null,
                FrameworkRevision: proof == "SharedComplete.lean"
                    ? Environment.GetEnvironmentVariable("TLALINK_LEANCIL_REVISION") : null,
                FrameworkRepository: proof == "SharedComplete.lean"
                    ? Environment.GetEnvironmentVariable("TLALINK_LEANCIL_REPOSITORY") : null));
            return config;
        }
        string good = Config("Complete.lean");
        string FrameworkSource() => Environment.GetEnvironmentVariable("TLALINK_LEANCIL_SOURCE") ??
            Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(tools.Leancil.Path))!, "source");
        string run = Path.Combine(work, "positive");
        test("LeanCIL proves a CSharp decrement matches a natural-number transition and retains its helper closure", () =>
        {
            var execution = TestCli.Run(["leancil", "check", "--config", good, "--output", run, "--timeout", "1200"]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            LeanCilResult result = ProjectInputs.Read<LeanCilResult>(Path.Combine(run, "result.json"));
            CoreTests.Equal("passed", result.Status);
            LeanCilClosure closure = LeanCilBackend.ReadNative<LeanCilClosure>(
                Path.Combine(run, "method-000", "extracted", "identity.json"));
            CoreTests.Equal(2, closure.Methods.Count);
            CoreTests.True(closure.Methods.Any(m => m.Signature.Contains("Decrement", StringComparison.Ordinal)));
            CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", Path.Combine(run, "result.json"),
                "--current", "true"]).Code);
        });
        void Reject(string proof, string directory)
        {
            var execution = TestCli.Run(["leancil", "check", "--config", Config(proof),
                "--output", Path.Combine(work, directory), "--timeout", "1200"]);
            if (execution.Code != 1) throw new InvalidOperationException(execution.Json);
        }
        test("LeanCIL rejects sorry rather than accepting a proof control", () => Reject("WrongComplete.lean", "wrong"));
        test("LeanCIL rejects a trivial unrelated theorem with the correct source binding", () => Reject("Unrelated.lean", "unrelated"));
        test("LeanCIL archive rejects a changed extracted method token even when artifact hashes are refreshed", () =>
        {
            string relative = Path.Combine("method-000", "extracted", "identity.json");
            string identity = Path.Combine(run, relative);
            string resultFile = Path.Combine(run, "result.json");
            string originalIdentity = Files.Read(identity), originalResult = Files.Read(resultFile);
            try
            {
                JsonObject changed = JsonNode.Parse(originalIdentity)!.AsObject();
                changed["methods"]![0]!["token"] = changed["methods"]![0]!["token"]!.GetValue<int>() + 1;
                File.WriteAllText(identity, changed.ToJsonString());
                LeanCilResult result = ProjectInputs.Read<LeanCilResult>(resultFile);
                Dictionary<string, string> artifacts = new(result.Artifacts, StringComparer.Ordinal) {
                    [relative] = Files.Hash(identity)
                };
                File.WriteAllText(resultFile, JsonSerializer.Serialize(result with {
                    Artifacts = artifacts,
                    Methods = [result.Methods.Single() with { ClosureSha256 = Files.Hash(identity) }]
                }, Files.Json));
                CoreTests.Equal(1, TestCli.Run(["leancil", "read", "--result", resultFile]).Code);
            }
            finally
            {
                File.WriteAllText(identity, originalIdentity);
                File.WriteAllText(resultFile, originalResult);
            }
        });
        test("LeanCIL pins and verifies an explicitly imported Lean state-transition module", () =>
        {
            string output = Path.Combine(work, "shared");
            var execution = TestCli.Run(["leancil", "check", "--config", Config("SharedComplete.lean"),
                "--output", output, "--timeout", "1200"]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            LeanCilResult result = ProjectInputs.Read<LeanCilResult>(Path.Combine(output, "result.json"));
            CoreTests.Equal(Files.Hash(Path.Combine(work, "Common.lean")),
                result.Fingerprints[Path.Combine(work, "Common.lean")]);
            CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", Path.Combine(output, "result.json"),
                "--current", "true"]).Code);
        });
        if (Environment.GetEnvironmentVariable("TLALINK_LEANCIL_REVISION") is { Length: > 0 } revision)
        {
            test("LeanCIL selected effects prove normal compiled execution and track descriptor drift", () =>
            {
                string proof = Path.Combine(work, "ExternalRead.lean");
                string effects = Path.Combine(work, "external-effects.json");
                File.WriteAllText(effects, """
                    {"schema":1,"opaqueTypes":["System.Object"],"calls":[{
                      "assembly":"System.Threading, Version=11.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a",
                      "signature":"System.Int32 System.Threading.Volatile::Read(System.Int32&)"}]}
                    """);
                string scope = Path.Combine(work, "external-scope.json");
                Files.WriteNew(scope, new CorrespondenceConfiguration(4, "correspondence-scope", 4,
                    [new("external", "lean", [proof])]));
                string config = Path.Combine(work, "external.json");
                Files.WriteNew(config, new LeanCilAnalysis(4, "leancil-verify", "external", assembly,
                    "Release", "net11.0", tools, ["ExternalCounter.cs"], [], [], scope,
                    [new("external::read", "LeanCilExample.ExternalCounter::Read(int)", [],
                        proof, "ExternalProof.correctness", [])],
                    FrameworkSource: FrameworkSource(), FrameworkRevision: revision, ExternalEffects: effects,
                    FrameworkRepository: Environment.GetEnvironmentVariable("TLALINK_LEANCIL_REPOSITORY")));
                string output = Path.Combine(work, "external");
                var execution = TestCli.Run(["leancil", "check", "--config", config,
                    "--output", output, "--timeout", "1800"]);
                if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
                string result = Path.Combine(output, "result.json");
                CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", result, "--current", "true"]).Code);
                File.AppendAllText(effects, "\n");
                CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", result]).Code);
                CoreTests.Equal(2, TestCli.Run(["leancil", "read", "--result", result, "--current", "true"]).Code);
            });
        }
        test("LeanCIL project execution acceptance and reporting retain the compiled-contract boundary", () =>
        {
            string policy = Path.Combine(work, "requirements.json");
            string project = Path.Combine(work, "tlalink.project.json");
            string output = Path.Combine(work, "workflow");
            Files.WriteNew(policy, new AcceptancePolicy(4, "acceptance-policy", "leancil-workflow",
                [new("compiled-completion", "completion", "proof", "passed",
                    ConfigSha256: Files.Hash(good), Claim: LeanCilBackend.Claim)]));
            Files.WriteNew(project, new AnalysisProject(4, "analysis-project", "leancil-workflow", new(),
                new("net10.0", "14", "enable", false, true, null, []), policy,
                [new("completion", [new("proof", "leancil-verify", [], 1200, Config: good)])], [], "reviews"));
            var execution = TestCli.Run(["project", "run", "--project", project, "--scenario", "completion", "--output", output]);
            if (execution.Code != 0) throw new InvalidOperationException(execution.Json);
            var accepted = TestCli.Run(["project", "accept", "--project", project, "--run", output]);
            if (accepted.Code != 0) throw new InvalidOperationException(accepted.Json);
            using JsonDocument evaluation = JsonDocument.Parse(accepted.Json);
            CoreTests.Equal("accepted", evaluation.RootElement.GetProperty("acceptance_status").GetString());
            string report = Path.Combine(work, "workflow-report.md");
            var reported = TestCli.Run(["project", "report", "--project", project, "--run", output, "--output", report]);
            if (reported.Code != 0) throw new InvalidOperationException(reported.Json);
            CoreTests.True(Files.Read(report).Contains("caller concurrency", StringComparison.Ordinal));
        });
        test("LeanCIL reports the unchanged locking rundown primitive as incomplete with native Monitor blockers", () =>
        {
            string output = Path.Combine(work, "gate");
            CoreTests.Equal(2, TestCli.Run(["leancil", "check", "--config", Config("Gate.lean", gate: true),
                "--output", output, "--timeout", "120"]).Code);
            LeanCilResult result = ProjectInputs.Read<LeanCilResult>(Path.Combine(output, "result.json"));
            CoreTests.True(result.Methods.Single().Blockers.Any(b => b.Construct.Contains("Monitor::Enter", StringComparison.Ordinal)));
            CoreTests.True(result.Methods.Single().Blockers.SelectMany(b => b.Sites).Any(s => s.IlOffset != null));
            CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", Path.Combine(output, "result.json")]).Code);
        });
        test("LeanCIL archive rejects changed assembly bytes and tampered contract pins", () =>
        {
            string binary = Path.Combine(work, "changed.dll");
            File.Copy(assembly, binary);
            string resultFile = Path.Combine(run, "result.json");
            LeanCilResult result = ProjectInputs.Read<LeanCilResult>(resultFile);
            string project = Path.Combine(work, "Leaf.csproj");
            System.Xml.Linq.XDocument changed = System.Xml.Linq.XDocument.Load(project);
            changed.Descendants("Compile").Single(e => (string?)e.Attribute("Include") == "Leaf.cs")
                .SetAttributeValue("Include", "ChangedLeaf.cs");
            changed.Save(project);
            ProjectWorkflow.Invoke(tools.Dotnet.Path, ["build", project, "-c", "Release", "--nologo"],
                work, 120, "changed-build");
            CoreTests.True(Files.Hash(assembly) != result.Fingerprints[assembly]);
            CoreTests.Equal(2, TestCli.Run(["leancil", "read", "--result", resultFile, "--current", "true"]).Code);
            var accepted = TestCli.Run(["project", "accept", "--project", Path.Combine(work, "tlalink.project.json"),
                "--run", Path.Combine(work, "workflow")]);
            CoreTests.Equal(2, accepted.Code);
            using JsonDocument stale = JsonDocument.Parse(accepted.Json);
            CoreTests.Equal("stale", stale.RootElement.GetProperty("current_applicability").GetString());
            File.Copy(binary, assembly, overwrite: true);
            string import = Path.Combine(work, "bad.leancil.contracts");
            File.WriteAllText(import, "{}");
            LeanCilAnalysis analysis = ProjectInputs.Read<LeanCilAnalysis>(good);
            string bad = Path.Combine(work, "bad-import.json");
            Files.WriteNew(bad, analysis with { ContractImports = [new(import, new string('0', 64))] });
            CoreTests.ThrowsAny<InputException>(() => LeanCilBackend.Load(bad, new(FilePaths.Comparer)));
            CoreTests.Equal("passed", result.Status);
        });
        test("LeanCIL missing tools remain incomplete and never provision during analysis", () =>
        {
            LeanCilAnalysis analysis = ProjectInputs.Read<LeanCilAnalysis>(good);
            string config = Path.Combine(work, "missing-tool.json");
            Files.WriteNew(config, analysis with { Tools = tools with {
                Leancil = tools.Leancil with { Path = Path.Combine(work, "missing-tool.dll") }
            } });
            string output = Path.Combine(work, "missing-tool");
            CoreTests.Equal(2, TestCli.Run(["leancil", "check", "--config", config, "--output", output]).Code);
            CoreTests.True(!File.Exists(Path.Combine(work, "missing-tool.dll")));
            CoreTests.Equal(0, TestCli.Run(["leancil", "read", "--result", Path.Combine(output, "result.json")]).Code);
        });
    }
}
