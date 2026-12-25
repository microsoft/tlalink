namespace TlaLink.Tests;

internal static class RustStructuredTests
{
    internal static void Register(Action<string, Action> test, string root, string work, bool veil)
    {
        test("Structured Rust path dependencies typed captures Drop and handoffs match " + (veil ? "Veil" : "TLC"), () =>
        {
            string fixture = Path.Combine(work, veil ? "structured-veil" : "structured-tlc");
            Directory.CreateDirectory(Path.Combine(fixture, "support"));
            string canonical = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "RustStructured");
            foreach (string file in new[] { "Cargo.toml", "Cargo.lock", "main.rs", "Gate.tla", "Gate.cfg", "Gate.lean",
                Path.Combine("support", "Cargo.toml"), Path.Combine("support", "lib.rs") })
                File.Copy(Path.Combine(canonical, file), Path.Combine(fixture, file));
            File.Copy(Path.Combine(root, "examples", "RustLifecycle", "trace_runtime.rs"), Path.Combine(fixture, "trace_runtime.rs"));
            var tools = RustTraceTests.Tools();
            Files.WriteNew(Path.Combine(fixture, "scope.json"), new CorrespondenceConfiguration(4, "correspondence-scope", 4,
                [new("gate", veil ? "veil" : "tla", [veil ? "Gate.lean" : "Gate.tla"],
                    RequiredBindings: ["gate::active", "gate::acquire", "gate::release", "gate::close"])]));
            string config = Path.Combine(fixture, "analysis.json");
            string bridge = Environment.GetEnvironmentVariable("TLALINK_RUST_BRIDGE") ??
                Path.Combine(root, ".tools", "rust-bridge", "target", "release",
                    OperatingSystem.IsWindows() ? "tlalink-rust-bridge.exe" : "tlalink-rust-bridge");
            string sourceConfig = Path.Combine(fixture, "source.json");
            Files.WriteNew(sourceConfig, new RustSourceAnalysis(4, "rust-source-analysis", "Cargo.toml",
                ["main.rs", "trace_runtime.rs"], new(bridge, Files.Hash(bridge)),
                new(tools.Cargo, Files.Hash(tools.Cargo)), new(tools.Rustc, Files.Hash(tools.Rustc)), [], false,
                ContextInputs: [Path.Combine("support", "Cargo.toml"), Path.Combine("support", "lib.rs")]));
            RustSourceResult source = RustSource.Check(sourceConfig, Path.Combine(fixture, "source-inventory"), 180);
            if (source.Status != "ready") throw new InvalidOperationException(System.Text.Json.JsonSerializer.Serialize(source.Diagnostics, Files.Json));
            string linkConfig = Path.Combine(fixture, "links.json");
            Files.WriteNew(linkConfig, new RustLinkAnalysis(4, "rust-link-analysis", "source.json", "scope.json", "gate"));
            foreach (string name in new[] { "active", "acquire", "release", "close" })
            {
                string id = source.Native.Symbols.Single(s => s.Name == name).Id;
                List<string> command = ["rust", "links", "--config", linkConfig, "--binding", "gate::" + name,
                    "--symbol", id, "--output", Path.Combine(fixture, "link-" + name), "--timeout", "180"];
                if (!veil) command.AddRange(["--jar", TestTools.Jar(root)]);
                var edit = TestCli.Run(command.ToArray());
                if (edit.Code != 0) throw new InvalidOperationException(edit.Json);
            }
            List<string> inspect = ["rust", "links", "--config", linkConfig, "--output", Path.Combine(fixture, "links-inspect"), "--timeout", "180"];
            if (!veil) inspect.AddRange(["--jar", TestTools.Jar(root)]);
            var inspected = TestCli.Run(inspect.ToArray());
            if (inspected.Code != 0) throw new InvalidOperationException(inspected.Json);
            RustTraceAnalysis analysis = new(4, "rust-trace-analysis", "scope.json", "gate", "Cargo.toml", "rust-structured",
                ["main.rs", "trace_runtime.rs"], new(tools.Cargo, Files.Hash(tools.Cargo)),
                new(tools.Rustc, Files.Hash(tools.Rustc)), veil ? null : "Gate.cfg",
                [Path.Combine("support", "Cargo.toml"), Path.Combine("support", "lib.rs")],
                SourceAnalysis: "source.json",
                Backend: veil ? "veil" : "tlc", Module: veil ? "RustGate" : null);
            Files.WriteNew(config, analysis);
            foreach (var scenario in new[] { (Name: "valid", Args: Array.Empty<string>(), Expected: "conforms"),
                (Name: "threaded", Args: new[] { "--threaded" }, Expected: "conforms"),
                (Name: "leak", Args: new[] { "--leak" }, Expected: "rejected") })
            {
                string output = Path.Combine(fixture, scenario.Name);
                List<string> command = ["rust", "check", "--config", config, "--output", output, "--timeout", "180"];
                if (!veil) command.AddRange(["--jar", TestTools.Jar(root)]);
                foreach (string argument in scenario.Args) command.AddRange(["--arg", argument]);
                var result = TestCli.Run(command.ToArray());
                if (result.Code != (scenario.Expected == "conforms" ? 0 : 1)) throw new InvalidOperationException(result.Json);
                RustTraceResult recorded = ProjectInputs.Read<RustTraceResult>(Path.Combine(output, "result.json"));
                CoreTests.Equal(scenario.Expected, recorded.Status);
                var read = TestCli.Run(["rust", "read", "--result", Path.Combine(output, "result.json"), "--current", "true"]);
                if (read.Code != 0) throw new InvalidOperationException(read.Json);
            }
            if (veil)
            {
                File.Copy(Path.Combine(canonical, "GateProof.lean"), Path.Combine(fixture, "GateProof.lean"));
                string proofConfig = Path.Combine(fixture, "lean-proof.json");
                Files.WriteNew(proofConfig, new LeanVerificationAnalysis(4, "lean-verification", ["GateProof.lean"],
                    "GateProof", ["StructuredGate.initial_safe", "StructuredGate.step_preserves", "StructuredGate.history_preserves"],
                    ["propext", "Classical.choice", "Quot.sound"]));
                string proofOutput = Path.Combine(fixture, "lean-proof");
                LeanVerificationResult proof = LeanVerification.Run(proofConfig, proofOutput, 180);
                if (proof.Status != "passed")
                    throw new InvalidOperationException("Lean model proof failed: " + Files.Read(Path.Combine(proofOutput, "lean.log")));
            }
        });
    }
}
