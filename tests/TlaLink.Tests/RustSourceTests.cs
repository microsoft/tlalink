namespace TlaLink.Tests;

public static class RustSourceTests
{
    public static void Register(Action<string, Action> test, string root, string work)
    {
        test("Rust semantic bridge resolves native symbols calls references and feature context", () =>
        {
            string bridge = Environment.GetEnvironmentVariable("TLALINK_RUST_BRIDGE") ??
                Path.Combine(root, ".tools", "rust-bridge", "target", "release",
                    OperatingSystem.IsWindows() ? "tlalink-rust-bridge.exe" : "tlalink-rust-bridge");
            if (!File.Exists(bridge)) throw new FileNotFoundException("Build the pinned Rust source bridge explicitly.", bridge);
            var tools = RustTraceTests.Tools();
            string fixture = Path.Combine(work, "rust-source");
            Directory.CreateDirectory(fixture);
            foreach (string name in new[] { "Cargo.toml", "Cargo.lock", "lib.rs", "arithmetic.rs" })
                File.Copy(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "RustSource", name), Path.Combine(fixture, name));
            RustSourceAnalysis analysis = new(4, "rust-source-analysis", "Cargo.toml", ["lib.rs", "arithmetic.rs"],
                new(bridge, Files.Hash(bridge)), new(tools.Cargo, Files.Hash(tools.Cargo)),
                new(tools.Rustc, Files.Hash(tools.Rustc)), [], false);
            string config = Path.Combine(fixture, "source.json");
            Files.WriteNew(config, analysis);
            string output = Path.Combine(work, "source-inventory");
            var run = TestCli.Run(["rust", "inspect", "--config", config, "--output", output, "--timeout", "180"]);
            Require(run, 0);
            RustSourceResult result = ProjectInputs.Read<RustSourceResult>(Path.Combine(output, "result.json"));
            CoreTests.Equal("ready", result.Status);
            foreach (string name in new[] { "Counter", "value", "Transform", "increment", "generic_call", "asynchronous" })
                if (!result.Symbols.Any(s => s.Name == name)) throw new InvalidOperationException("Missing Rust symbol " + name);
            CoreTests.True(result.Symbols.Single(s => s.Name == "increment").Signature?.Contains("u32", StringComparison.Ordinal) == true);
            CoreTests.Equal("u32", result.Symbols.Single(s => s.Name == "value").Signature);
            CoreTests.True(result.Calls.Any(c => c.Expression.Contains("arithmetic::increment", StringComparison.Ordinal) && c.Target != null));
            CoreTests.True(result.Calls.Any(c => c.Expression.Contains("handler.apply", StringComparison.Ordinal) && c.Target != null));
            CoreTests.True(result.Native.Members.Any(m => m.Awaits.Count > 0));
            CoreTests.True(result.References.Count > 0);
            CoreTests.True(result.Symbols.All(s => s.Name != "alternate"));
            CoreTests.True(result.Native.Inactive.Count > 0);
            Require(TestCli.Run(["rust", "read-source", "--result", Path.Combine(output, "result.json"), "--current", "true"]), 0);
            string project = Path.Combine(fixture, "tlalink.project.json");
            Files.WriteNew(project, new ProjectAuthoring(4, "analysis-project", "rust-source",
                new(), new("net10.0", "14", "enable", false, true, null, []), "requirements.json",
                [new("source", [new("inspect", "rust-source", TimeoutSeconds: 180, Config: "source.json")])],
                "reviews", AnnotationVersion: 4));
            Files.WriteNew(Path.Combine(fixture, "requirements.json"), new AcceptancePolicy(4, "acceptance-policy", "rust-source",
                [new("resolved", "source", "inspect", "passed", ConfigSha256: Files.Hash(config))]));
            string projectRun = Path.Combine(work, "rust-source-project");
            Require(TestCli.Run(["project", "run", "--project", project, "--scenario", "source", "--output", projectRun]), 0);
            Require(TestCli.Run(["project", "accept", "--project", project, "--run", projectRun]), 0);

            string id = result.Symbols.Single(s => s.Name == "increment").Id;
            string queryOutput = Path.Combine(work, "rust-symbol-query");
            Require(TestCli.Run(["rust", "symbols", "references", "--config", config, "--id", id,
                "--output", queryOutput, "--timeout", "180"]), 0);
            RustSourceResult references = ProjectInputs.Read<RustSourceResult>(Path.Combine(queryOutput, "result.json"));
            CoreTests.Equal(id, references.Symbols.Single().Id);
            CoreTests.True(references.References.Count > 0);
            string findOutput = Path.Combine(work, "rust-find");
            Require(TestCli.Run(["rust", "symbols", "find", "--config", config, "--name", "apply",
                "--output", findOutput, "--timeout", "180"]), 0);
            CoreTests.Equal(2, ProjectInputs.Read<RustSourceResult>(Path.Combine(findOutput, "result.json")).Symbols.Count);
            RustSourceSymbol field = result.Symbols.Single(s => s.Name == "value");
            string resolveOutput = Path.Combine(work, "rust-resolve");
            Require(TestCli.Run(["rust", "symbols", "resolve", "--config", config, "--file", field.Location.Path,
                "--line", field.Location.Line.ToString(), "--column", field.Location.Column.ToString(),
                "--output", resolveOutput, "--timeout", "180"]), 0);
            CoreTests.Equal(field.Id, ProjectInputs.Read<RustSourceResult>(Path.Combine(resolveOutput, "result.json")).Symbols.Single().Id);

            string alternateConfig = Path.Combine(fixture, "alternate.json");
            Files.WriteNew(alternateConfig, analysis with { Features = ["alternate"] });
            string alternateOutput = Path.Combine(work, "rust-alternate");
            Require(TestCli.Run(["rust", "inspect", "--config", alternateConfig, "--output", alternateOutput, "--timeout", "180"]), 0);
            CoreTests.True(ProjectInputs.Read<RustSourceResult>(Path.Combine(alternateOutput, "result.json"))
                .Symbols.Any(s => s.Name == "alternate"));
            File.AppendAllText(Path.Combine(fixture, "lib.rs"), "\n// Source changed after collection.\n");
            Require(TestCli.Run(["rust", "read-source", "--result", Path.Combine(output, "result.json"), "--current", "true"]), 2);
            Require(TestCli.Run(["rust", "read-source", "--result", Path.Combine(output, "result.json")]), 0);
            File.Copy(Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "RustSource", "BrokenArithmetic.rs"),
                Path.Combine(fixture, "arithmetic.rs"), overwrite: true);
            string brokenOutput = Path.Combine(work, "rust-broken");
            Require(TestCli.Run(["rust", "inspect", "--config", config, "--output", brokenOutput, "--timeout", "180"]), 2);
            CoreTests.True(ProjectInputs.Read<RustSourceResult>(Path.Combine(brokenOutput, "result.json")).Native.Diagnostics.Count > 0);
        });
    }

    private static void Require((int Code, string Json) result, int expected)
    {
        if (result.Code != expected) throw new InvalidOperationException($"Expected {expected}, got {result.Code}: {result.Json}");
    }
}
