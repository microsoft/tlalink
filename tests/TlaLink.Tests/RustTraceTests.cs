using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TlaLink.Runtime;

namespace TlaLink.Tests;

public static class RustTraceTests
{
    public static void RegisterCore(Action<string, Action> test)
    {
        test("Rust dependency evidence preserves escaped spaces and Windows separators", () =>
        {
            string root = Path.GetTempPath();
            List<string> inputs = RustExecution.Dependencies("binary: src/main.rs src/with\\ space.rs\n", root);
            CoreTests.Equal(FilePaths.Full("src/main.rs", root), inputs[0]);
            CoreTests.Equal(FilePaths.Full("src/with space.rs", root), inputs[1]);
            if (OperatingSystem.IsWindows())
                CoreTests.Equal(@"C:\src\main.rs", RustExecution.Dependencies(@"C:\bin\app.exe: C:\src\main.rs", root).Single());
        });
        test("Rust manual captures reject source selectors and unsupported observation promises", () =>
        {
            FormalTarget target = new("lifecycle", "tla", [], RequiredBindings: ["lifecycle::acquire"]);
            CaptureAnnotation capture = new("lifecycle::acquire", CapturePoint.Commit,
                CaptureClassification.Transition, "1", "1");
            FormalLinkDeclaration declaration = new(new("lifecycle::acquire", "manual emission"),
                new("Acquire", "Lifecycle", "operator", new("Lifecycle.tla", 1, 1), ""), 0, [capture]);
            CoreTests.Equal(1, RustTrace.Events([declaration], target).Count);
            Reject(() => RustTrace.Events([declaration with {
                Binding = declaration.Binding with { Source = new("M:NotRust") }
            }], target));
            Reject(() => RustTrace.Events([declaration with { Captures = [capture with { Observe = ["lifecycle::active"] }] }], target));
            string comment = "(* @link {\"bind\":[{\"id\":\"lifecycle::acquire\",\"reason\":\"manual\"}],\"capture\":[{\"binding\":\"lifecycle::acquire\",\"actor\":\"1\",\"operation\":\"1\",\"point\":\"commit\",\"classification\":\"transition\"}]} *)";
            string text = comment + "\nAcquire == TRUE";
            List<NativeDeclarationSpan> spans = [new(declaration.Endpoint, comment.Length + 1, text.Length)];
            List<(int, int, string)> comments = ModelScope.FormalComments(text);
            Reject(() => FormalCorrespondence.Attach("Lifecycle.tla", text, spans, comments));
            CoreTests.Equal(1, FormalCorrespondence.Attach("Lifecycle.tla", text, spans, comments,
                implementationLanguage: ImplementationLanguage.Rust).Count);
        });
        test("Rust capture rejects invented ordering and concurrent-thread claims", () =>
        {
            EventBinding binding = new("lifecycle", "lifecycle::acquire", "Acquire", 0, "commit", "transition", []) {
                Binding = "lifecycle::acquire"
            };
            InstrumentManifest manifest = new(4, "binding", [], [], [binding], "");
            TraceEvent entry = new(1, "lifecycle", "lifecycle::acquire", "commit", "transition",
                TraceScalar.From(1), TraceScalar.From(1), TraceScalar.From(1), [], null, 1, [], []);
            TraceEnvelope trace = new(4, "trace", "binding", true, 1, "rust", "", "", [], [entry], "");
            RustExecution.RequireSupportedTrace(trace, manifest);
            Reject(() => RustExecution.RequireSupportedTrace(trace with { Events = [entry with { Thread = 2 }] }, manifest));
            Reject(() => RustExecution.RequireSupportedTrace(trace with { Events = [entry with { Predecessors = [1] }] }, manifest));
        });
    }

    public static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        test("Rust Cargo execution and defect control pass project acceptance and archive checks", () =>
        {
            string fixture = Path.Combine(work, "rust-lifecycle");
            Directory.CreateDirectory(fixture);
            string samples = Path.Combine(root, "examples", "RustLifecycle");
            foreach (string name in new[] { "Cargo.toml", "Cargo.lock", "main.rs", "trace_runtime.rs", "Lifecycle.tla", "Lifecycle.cfg", "scope.json" })
                File.Copy(Path.Combine(samples, name), Path.Combine(fixture, name));
            (string cargo, string rustc) = Tools();
            string jar = TestTools.Jar(root);
            string config = Path.Combine(fixture, "rust-trace.json");
            RustTraceAnalysis analysis = new(4, "rust-trace-analysis", "scope.json", "lifecycle", "Cargo.toml",
                "rust-lifecycle", ["main.rs", "trace_runtime.rs"], new(cargo, Files.Hash(cargo)),
                new(rustc, Files.Hash(rustc)), "Lifecycle.cfg");
            Files.WriteNew(config, analysis);
            string project = Path.Combine(fixture, "tlalink.project.json");
            Files.WriteNew(project, new ProjectAuthoring(4, "analysis-project", "rust-lifecycle",
                new(Jar: new(jar, Files.Hash(jar))), new("net10.0", "14", "enable", false, true, null, []),
                "requirements.json",
                [new("lifecycle", [
                    new("valid", "rust-trace", TimeoutSeconds: 120, Config: "rust-trace.json"),
                    new("leak", "rust-trace", TimeoutSeconds: 120, Config: "rust-trace.json", Arguments: ["--leak"])
                ])], "reviews", AnnotationVersion: 4));
            Files.WriteNew(Path.Combine(fixture, "requirements.json"), new AcceptancePolicy(4, "acceptance-policy", "rust-lifecycle", [
                new("valid", "lifecycle", "valid", "passed", ConfigSha256: Files.Hash(config)),
                new("leak", "lifecycle", "leak", "rejected", Diagnostic: ErrorCode.TraceRejected.Id(), ConfigSha256: Files.Hash(config))
            ]));
            string run = Path.Combine(work, "rust-run");
            var preflight = TestCli.Run(["project", "check", "--project", project]);
            Require(preflight, 0);
            var execution = TestCli.Run(["project", "run", "--project", project, "--scenario", "lifecycle", "--output", run]);
            Require(execution, 0);
            string valid = Path.Combine(run, "valid", "engine"), leak = Path.Combine(run, "leak", "engine");
            RustTraceResult validResult = ProjectInputs.Read<RustTraceResult>(Path.Combine(valid, "result.json"));
            CoreTests.Equal("conforms", validResult.Status);
            CoreTests.Equal("rejected", ProjectInputs.Read<RustTraceResult>(Path.Combine(leak, "result.json")).Status);
            CoreTests.Equal(3, validResult.Validation.EventCount);
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json"), "--current", "true", "--format", "summary"]), 0);
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(leak, "result.json")]), 0);
            Require(TestCli.Run(["project", "accept", "--project", project, "--run", run]), 0);
            Require(TestCli.Run(["project", "report", "--project", project, "--run", run,
                "--output", Path.Combine(work, "rust-report.md")]), 0);
            ExecutionReceipt receipt = ProjectInputs.Read<ExecutionReceipt>(Path.Combine(valid, "execution", "execution.json"));
            CoreTests.Equal(ImplementationLanguage.Rust, receipt.Language);
            CoreTests.Equal(2, receipt.CompileInputs.Count);
            CoreTests.True(receipt.BuildInputs.ContainsKey(cargo) && receipt.BuildInputs.ContainsKey(rustc));
            string configuration = receipt.MissingBuildInputs.Single(p => p.EndsWith(Path.Combine("cargo-home", "config.toml"), StringComparison.Ordinal));
            File.WriteAllText(configuration, "");
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json"), "--current", "true"]), 2);
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json")]), 0);
            File.Delete(configuration);

            File.AppendAllText(Path.Combine(fixture, "main.rs"), "\n// Changed after evidence collection.\n");
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json"), "--current", "true"]), 2);
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json")]), 0);
            var stale = TestCli.Run(["project", "accept", "--project", project, "--run", run]);
            CoreTests.True(stale.Code != 0 && stale.Json.Contains("stale", StringComparison.Ordinal));

            RustTraceResult forged = validResult with { Status = "rejected" };
            CoreTests.True(RustTrace.Validate(forged, valid, false).Count > 0);
            string native = Path.Combine(valid, "execution", "native-trace.json");
            JsonObject corrupted = JsonNode.Parse(Files.Read(native))!.AsObject();
            corrupted["events"]![0]!["thread"] = 2;
            File.WriteAllText(native, corrupted.ToJsonString(Files.Json));
            Require(TestCli.Run(["rust", "read", "--result", Path.Combine(valid, "result.json")]), 1);

            RustTraceAnalysis missing = analysis with { Sources = ["main.rs"] };
            Files.WriteNew(Path.Combine(fixture, "missing-source.json"), missing);
            var incomplete = TestCli.Run(["rust", "check", "--config", Path.Combine(fixture, "missing-source.json"),
                "--jar", jar, "--output", Path.Combine(work, "missing-source"), "--timeout", "120"]);
            CoreTests.Equal(2, incomplete.Code);
        });
    }

    internal static (string Cargo, string Rustc) Tools()
    {
        string? rustc = Environment.GetEnvironmentVariable("TLALINK_RUSTC");
        string? cargo = Environment.GetEnvironmentVariable("TLALINK_CARGO");
        if (rustc != null && cargo != null) return (FilePaths.Full(cargo), FilePaths.Full(rustc));
        ProcessStartInfo start = new(ProjectWorkflow.Executable("rustc")) {
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("--print"); start.ArgumentList.Add("sysroot");
        using Process process = Process.Start(start)!;
        string sysroot = process.StandardOutput.ReadToEnd().Trim();
        string error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30000) || process.ExitCode != 0)
            throw new InvalidOperationException("Rust prerequisite unavailable: " + error);
        string extension = OperatingSystem.IsWindows() ? ".exe" : "";
        return (Path.Combine(sysroot, "bin", "cargo" + extension), Path.Combine(sysroot, "bin", "rustc" + extension));
    }

    private static void Require((int Code, string Json) result, int expected)
    {
        if (result.Code != expected) throw new InvalidOperationException($"Expected {expected}, got {result.Code}: {result.Json}");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InputException) { return; }
        throw new InvalidOperationException("Expected explicit rejection of unsupported Rust input.");
    }
}
