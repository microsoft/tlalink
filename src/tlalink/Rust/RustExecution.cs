using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TlaLink.Runtime;

namespace TlaLink;

public static class RustExecution
{
    public const string Boundary = "Tool-observed offline Cargo build and launched executable, explicit compiler-confirmed sources, " +
        "and pinned compiler/runtime libraries. Manual typed emissions and explicit causal handoffs are trusted, not authenticated or compiler-proven. " +
        "System linker/platform libraries are outside the retained closure; no Rust refinement, memory-safety or progress proof.";

    private sealed record CargoTarget(List<string> Kind, string Name, string SrcPath);
    private sealed record CargoPackage(string Id, string ManifestPath, List<JsonElement> Dependencies, List<CargoTarget> Targets);
    private sealed record CargoMetadata(List<CargoPackage> Packages, string WorkspaceRoot);
    private sealed record CargoArtifact(string Reason, string? Executable = null, bool? Success = null,
        List<string>? Filenames = null);

    public static ExecutionReceipt Run(RustTraceAnalysis analysis, string manifestPath, string output, int timeout,
        List<string> arguments)
    {
        output = FilePaths.Full(output);
        if (Directory.Exists(output) || File.Exists(output))
            throw Invalid("Rust execution output must be new.");
        Directory.CreateDirectory(output);
        Dictionary<string, string> inputs = new(FilePaths.Comparer);
        foreach (string path in RustWorkspace.Inputs(analysis.CargoManifest, analysis.Sources, analysis.ContextInputs))
            Files.Pin(inputs, path, Files.Hash(path));
        Dictionary<string, string> tools = new(FilePaths.Comparer);
        PinTool(analysis.Cargo, tools);
        PinTool(analysis.Rustc, tools);
        string version = CompilerVersion(analysis.Rustc.Path, output, timeout);
        string host = VersionField(version, "host");
        string sysroot = FilePaths.Full(Invoke(analysis.Rustc.Path, ["--print", "sysroot"], output, timeout, "rustc-sysroot").Trim());
        string libraries = FilePaths.Full(Invoke(analysis.Rustc.Path, ["--print", "target-libdir"], output, timeout, "rustc-libraries").Trim());
        List<string> libraryInputs = LibraryInputs(sysroot, libraries);
        foreach (string file in libraryInputs) Files.Pin(tools, file, Files.Hash(file));

        string workspace = Path.Combine(output, "workspace");
        string root = Path.GetDirectoryName(analysis.CargoManifest)!;
        RustWorkspace.Copy(analysis.CargoManifest, inputs.Keys, workspace, inputs);
        string copiedManifest = Path.Combine(workspace, "Cargo.toml");
        Dictionary<string, string> environment = new(StringComparer.Ordinal) {
            ["RUSTC"] = analysis.Rustc.Path, ["CARGO_HOME"] = Path.Combine(output, "cargo-home")
        };
        Directory.CreateDirectory(environment["CARGO_HOME"]);
        string cargoDirectory = Path.GetPathRoot(workspace)!;
        RejectConfiguration(cargoDirectory);
        List<string> missingConfiguration = MissingConfiguration(output, workspace);
        CheckMissingConfiguration(missingConfiguration);
        string metadataText = Invoke(analysis.Cargo.Path,
            ["metadata", "--offline", "--locked", "--no-deps", "--format-version", "1", "--manifest-path", copiedManifest],
            cargoDirectory, timeout, "cargo-metadata", environment, output);
        CargoMetadata metadata = JsonSerializer.Deserialize<CargoMetadata>(metadataText, Files.Json)
            ?? throw Invalid("Cargo did not report metadata.");
        List<CargoTarget> selected = metadata.Packages.SelectMany(p => p.Targets)
            .Where(t => t.Kind.SequenceEqual(["bin"]) && t.Name == analysis.Binary).ToList();
        HashSet<string> copied = inputs.Keys.Select(p => FilePaths.Full(Path.GetRelativePath(root, p), workspace))
            .ToHashSet(FilePaths.Comparer);
        if (!FilePaths.Comparer.Equals(metadata.WorkspaceRoot, workspace) || selected.Count != 1 ||
            metadata.Packages.Any(p => !copied.Contains(p.ManifestPath) ||
                p.Targets.Any(t => !copied.Contains(t.SrcPath) || t.Kind.Any(k => k is not ("bin" or "lib"))) ||
                p.Dependencies.Any(d => !d.TryGetProperty("path", out JsonElement path) ||
                    path.ValueKind != JsonValueKind.String ||
                    !copied.Contains(Path.Combine(path.GetString()!, "Cargo.toml")))) ||
            !analysis.Sources.Any(source => FilePaths.Comparer.Equals(selected[0].SrcPath,
                FilePaths.Full(Path.GetRelativePath(root, source), workspace))))
            throw Invalid("Rust execution needs one selected binary and explicitly pinned local workspace/path dependencies; generated code and registry dependencies are unsupported.");
        string targetDirectory = Path.Combine(output, "target");
        List<string> build = BuildArguments(copiedManifest, targetDirectory, analysis.Binary);
        string messages = Invoke(analysis.Cargo.Path, build, cargoDirectory, timeout, "cargo-build", environment, output);
        List<string> binaries = [];
        Dictionary<string, string> references = new(FilePaths.Comparer);
        int completedBuilds = 0;
        foreach (string line in messages.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            CargoArtifact artifact = JsonSerializer.Deserialize<CargoArtifact>(line, Files.Json)
                ?? throw Invalid("Malformed Cargo build message.");
            if (artifact.Reason == "compiler-artifact" && artifact.Executable != null)
                binaries.Add(FilePaths.Full(artifact.Executable));
            else if (artifact.Reason == "compiler-artifact" && artifact.Filenames is { Count: > 0 })
                foreach (string file in artifact.Filenames)
                {
                    string reference = ProjectAcceptance.SafePath(targetDirectory, Path.GetRelativePath(targetDirectory, file));
                    Files.Pin(references, reference, Files.Hash(reference));
                }
            else if (artifact.Reason == "build-finished" && artifact.Success == true)
                completedBuilds++;
            else if (artifact.Reason != "compiler-message")
                throw Invalid("Unsupported or incomplete Cargo build message: " + artifact.Reason);
        }
        if (binaries.Count != 1 || completedBuilds != 1)
            throw Invalid("Cargo must report exactly one executable and one successful build completion.");
        string binary = binaries.Single();
        _ = ProjectAcceptance.SafePath(targetDirectory, Path.GetRelativePath(targetDirectory, binary));
        string dependencyFile = Path.ChangeExtension(binary, ".d");
        List<string> consumed = Dependencies(Files.Read(dependencyFile), workspace);
        List<string> expectedSources = analysis.Sources.Select(p => FilePaths.Full(Path.GetRelativePath(root, p), workspace)).ToList();
        if (expectedSources.Any(p => !consumed.Contains(p, FilePaths.Comparer)) ||
            consumed.Any(p => !copied.Contains(p)))
            throw Invalid("Compiler dependency information includes undeclared inputs or omits an explicit Rust source.");
        foreach (string copy in consumed)
            if (Files.Hash(copy) != inputs[FilePaths.Full(Path.GetRelativePath(workspace, copy), root)])
                throw Invalid("Compiled Rust source changed: " + copy);
        ObservedExecution.Check(inputs); ObservedExecution.Check(tools); ObservedExecution.Check(references);
        CheckMissingConfiguration(missingConfiguration);
        InstrumentManifest manifest = Instrumentation.ReadManifest(manifestPath);
        string binaryHash = Files.Hash(binary), nativeTrace = Path.Combine(output, "native-trace.json");
        List<string> run = [nativeTrace, manifest.BindingId, .. arguments];
        Invoke(binary, run, workspace, timeout, "rust-run", environment, output);
        ObservedExecution.Check(inputs); ObservedExecution.Check(tools); ObservedExecution.Check(references);
        CheckMissingConfiguration(missingConfiguration);
        if (Files.Hash(binary) != binaryHash) throw Invalid("Rust executable changed during execution.");
        TraceEnvelope captured = TraceDocuments.Read(nativeTrace);
        if (!captured.Complete || captured.BindingId != manifest.BindingId ||
            !FilePaths.Comparer.Equals(captured.Executable, binary) || captured.Binaries.Count != 0)
            throw Invalid("Rust capture must report completion, the selected bindings and launched executable, without asserted binary hashes.");
        RequireSupportedTrace(captured, manifest);
        string trace = Path.Combine(output, "trace.json");
        Files.WriteNew(trace, captured with {
            Binaries = new(FilePaths.Comparer) { [binary] = binaryHash },
            Runtime = version.Trim(), Boundary = Boundary
        });
        RustCompilerContext context = new(analysis.Cargo.Path, analysis.Rustc.Path, version.Trim(), host, sysroot,
            libraries, libraryInputs, workspace, analysis.CargoManifest, analysis.Binary, analysis.ContextInputs);
        ExecutionReceipt receipt = new(Schema.Version, Files.Hash(manifestPath), trace, Files.Hash(trace),
            analysis.Sources.ToDictionary(p => p, p => inputs[p], FilePaths.Comparer), references,
            binary, binaryHash, "", new(StringComparer.Ordinal), build, run, Boundary) {
            Language = ImplementationLanguage.Rust, Rust = context,
            BuildInputs = inputs.Where(p => !analysis.Sources.Contains(p.Key, FilePaths.Comparer))
                .Concat(tools).ToDictionary(p => p.Key, p => p.Value, FilePaths.Comparer),
            MissingBuildInputs = missingConfiguration
        };
        Files.WriteNew(Path.Combine(output, "execution.json"), receipt);
        ValidateReceipt(receipt, manifest, TraceDocuments.Read(trace), p => p);
        return receipt;
    }

    internal static void ValidateReceipt(ExecutionReceipt receipt, InstrumentManifest manifest, TraceEnvelope trace,
        Func<string, string> input)
    {
        if (receipt.SchemaVersion != Schema.Version || receipt.Kind != "execution-receipt" ||
            receipt.Language != ImplementationLanguage.Rust || receipt.Rust is not { } context ||
            receipt.Sdk != "" || receipt.CompilerContext.Count != 0 ||
            receipt.CompileInputs.Count == 0 ||
            manifest.GeneratedFiles.Count != 0 || receipt.Boundary != Boundary ||
            !receipt.BuildInputs.ContainsKey(context.Cargo) || !receipt.BuildInputs.ContainsKey(context.Rustc) ||
            !receipt.BuildInputs.ContainsKey(context.CargoManifest) ||
            !receipt.BuildInputs.ContainsKey(Path.Combine(Path.GetDirectoryName(context.CargoManifest)!, "Cargo.lock")) ||
            (context.ContextInputs ?? []).Any(p => !receipt.BuildInputs.ContainsKey(p) && !receipt.CompileInputs.ContainsKey(p)) ||
            context.LibraryInputs.Count == 0 || context.LibraryInputs.Any(p => !receipt.BuildInputs.ContainsKey(p)) ||
            VersionField(context.Version, "host") != context.Host ||
            !trace.Complete || trace.BindingId != manifest.BindingId || trace.Runtime != context.Version ||
            !FilePaths.Comparer.Equals(trace.Executable, receipt.Binary) ||
            trace.Binaries.Count != 1 || trace.Binaries.GetValueOrDefault(receipt.Binary) != receipt.BinarySHA256 ||
            receipt.RunArguments.Count < 2 || receipt.RunArguments[1] != manifest.BindingId ||
            receipt.RunArguments[0] != Path.Combine(Path.GetDirectoryName(context.Workspace)!, "native-trace.json") ||
            receipt.TracePath != Path.Combine(Path.GetDirectoryName(context.Workspace)!, "trace.json") ||
            !receipt.BuildArguments.SequenceEqual(BuildArguments(Path.Combine(context.Workspace, "Cargo.toml"),
                Path.Combine(Path.GetDirectoryName(context.Workspace)!, "target"), context.BinaryName)) ||
            !receipt.MissingBuildInputs.SequenceEqual(MissingConfiguration(Path.GetDirectoryName(context.Workspace)!, context.Workspace)))
            throw Invalid("Rust execution receipt, compiler context or capture identity is inconsistent.");
        foreach (var pin in receipt.CompileInputs.Concat(receipt.References).Concat(receipt.BuildInputs).Append(new(receipt.Binary, receipt.BinarySHA256)))
            if (!File.Exists(input(pin.Key)) || Files.Hash(input(pin.Key)) != pin.Value)
                throw Invalid("Rust execution input changed: " + pin.Key);
        RequireSupportedTrace(trace, manifest);
    }

    internal static void RequireSupportedTrace(TraceEnvelope trace, InstrumentManifest manifest)
    {
        if (trace.Events.Length is < 1 or > 1000 || trace.EventCount != trace.Events.Length)
            throw Invalid("Rust pilot requires 1..1000 complete events.");
        Dictionary<string, long> last = new(StringComparer.Ordinal);
        Dictionary<string, long> observedGuards = new(StringComparer.Ordinal);
        for (int i = 0; i < trace.Events.Length; i++)
        {
            TraceEvent e = trace.Events[i];
            EventBinding? b = manifest.Events.SingleOrDefault(b => b.Model == e.Model && b.Step == e.Step);
            if (b == null || e.Sequence != i + 1 || e.Classification != "transition" ||
                e.Thread < 1 || !e.Connection.IsIdentity || !e.Actor.IsIdentity || !e.Operation.IsIdentity ||
                e.Guard is <= 0 || e.Entity != null || e.States != null ||
                b.Point != e.Point || b.Classification != e.Classification ||
                b.Entity || b.States != null)
                throw Invalid("Rust event metadata disagrees with its binding.");
            List<string> types = b.ArgumentTypes ?? [];
            if (types.Count != (e.Arguments?.Length ?? 0) || types.Count != b.Arity ||
                types.Select((type, index) => !HasType(e.Arguments![index], type)).Any(invalid => invalid))
                throw Invalid("Rust captured argument values disagree with their explicit types.");
            if (e.Observations.Count != b.Observations.Count || b.Observations.Count > 0 && e.Guard == null)
                throw Invalid("Rust observations require matching typed fields and one actual source guard.");
            foreach (Observation observation in b.Observations)
            {
                if (!e.Observations.TryGetValue(observation.Id, out TraceScalar? value) || !HasType(value, observation.Type) ||
                    observation.Arity != 0)
                    throw Invalid("Rust observed scalar disagrees with its binding.");
                if (observedGuards.TryGetValue(observation.Id, out long guard) && guard != e.Guard)
                    throw Invalid("One observed Rust field changed guard identity.");
                observedGuards[observation.Id] = e.Guard!.Value;
            }
            if (e.Causes.Distinct().Count() != e.Causes.Length || e.Causes.Any(p => p < 1 || p >= e.Sequence))
                throw Invalid("Rust causal handoff edges are invalid.");
            HashSet<long> expected = [.. e.Causes];
            string operation = "operation:" + JsonSerializer.Serialize(new object[] { e.Connection, e.Actor, e.Operation });
            string thread = "thread:" + e.Thread;
            foreach (string key in new[] { operation, thread }.Concat(e.Guard == null ? [] : ["guard:" + e.Guard.Value]))
            {
                if (last.TryGetValue(key, out long predecessor)) expected.Add(predecessor);
                last[key] = e.Sequence;
            }
            if (e.Predecessors.Distinct().Count() != e.Predecessors.Length || !expected.SetEquals(e.Predecessors))
                throw Invalid("Rust predecessors disagree with operation/thread order and explicit handoffs.");
        }
    }

    private static bool HasType(TraceScalar value, string type) => type switch {
        "int" => value.Kind == JsonValueKind.Number && value.Integer is >= int.MinValue and <= int.MaxValue,
        "bool" => value.Kind is JsonValueKind.True or JsonValueKind.False,
        "string" => value.Kind == JsonValueKind.String,
        _ => false
    };

    internal static List<string> Dependencies(string text, string workspace)
    {
        string logical = text.Replace("\\\r\n", "").Replace("\\\n", "").Split('\n')[0].TrimEnd('\r');
        int colon = logical.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0) throw Invalid("Rust compiler did not emit a supported dependency rule.");
        List<string> paths = [];
        StringBuilder token = new();
        for (int i = colon + 2; i < logical.Length; i++)
        {
            char c = logical[i];
            if (c == '\\' && i + 1 < logical.Length && logical[i + 1] is ' ' or '\\' or '#' or ':')
                token.Append(logical[++i]);
            else if (char.IsWhiteSpace(c))
            {
                if (token.Length > 0) { paths.Add(FilePaths.Full(token.ToString(), workspace)); token.Clear(); }
            }
            else token.Append(c);
        }
        if (token.Length > 0) paths.Add(FilePaths.Full(token.ToString(), workspace));
        if (paths.Count == 0 || paths.Distinct(FilePaths.Comparer).Count() != paths.Count)
            throw Invalid("Rust compiler dependency inputs are empty or duplicated.");
        return paths;
    }

    internal static List<string> LibraryInputs(string sysroot, string libraries) =>
        new[] { Path.Combine(sysroot, "bin"), Path.Combine(sysroot, "lib"), libraries }
            .Distinct(FilePaths.Comparer).Where(System.IO.Directory.Exists)
            .SelectMany(p => System.IO.Directory.EnumerateFiles(p, "*", SearchOption.TopDirectoryOnly))
            .Where(p => Path.GetExtension(p) is ".dll" or ".so" or ".dylib" or ".rlib" or ".rmeta" ||
                Path.GetFileName(p).Contains(".so.", StringComparison.Ordinal))
            .Select(p => FilePaths.Full(p)).Distinct(FilePaths.Comparer).Order(FilePaths.Comparer).ToList();

    private static List<string> BuildArguments(string manifest, string target, string binary) =>
        ["rustc", "--offline", "--locked", "--frozen", "--manifest-path", manifest,
            "--target-dir", target, "--bin", binary, "--message-format", "json", "--", "--emit=link,dep-info"];

    private static List<string> MissingConfiguration(string output, string workspace) =>
        new[] { "config", "config.toml" }.SelectMany(name => new[] {
            Path.Combine(Path.GetPathRoot(workspace)!, ".cargo", name),
            Path.Combine(output, "cargo-home", name)
        }).ToList();

    internal static void CheckMissingConfiguration(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            if (File.Exists(path) || Directory.Exists(path))
                throw Invalid("An absent Rust build configuration appeared: " + path);
    }

    private static void RejectConfiguration(string workspace)
    {
        for (DirectoryInfo? directory = new(workspace); directory != null; directory = directory.Parent)
            foreach (string file in new[] { "config", "config.toml" })
                if (File.Exists(Path.Combine(directory.FullName, ".cargo", file)))
                    throw Invalid("Ambient Cargo configuration is unsupported: " + directory.FullName);
    }

    internal static void PinTool(ToolPin pin, Dictionary<string, string> pins)
    {
        StageEvidence.RequireHash(pin.Sha256);
        if (!File.Exists(pin.Path) || Files.Hash(pin.Path) != pin.Sha256.ToLowerInvariant())
            throw Invalid("Rust tool pin differs: " + pin.Path);
        Files.Pin(pins, pin.Path, Files.Hash(pin.Path));
    }

    private static string VersionField(string text, string name) =>
        text.Split('\n').SingleOrDefault(line => line.StartsWith(name + ": ", StringComparison.Ordinal))?[(name.Length + 2)..].Trim()
        ?? throw Invalid("Rust compiler did not report " + name + ".");

    internal static string CompilerVersion(string rustc, string output, int timeout)
    {
        string version = Invoke(rustc, ["--version", "--verbose"], output, timeout, "rustc-version").Trim();
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream("TlaLink.native-toolchain.json")!;
        string minimum = Setup.NativeToolchainDocument.Read(new StreamReader(stream).ReadToEnd()).rust.minimum_version;
        if (!Version.TryParse(VersionField(version, "release"), out Version? selected) || selected < Version.Parse(minimum))
            throw Invalid("Rust compiler release must be at least " + minimum + ".");
        return version;
    }

    internal static string Invoke(string executable, List<string> arguments, string workingDirectory, int timeout,
        string label, Dictionary<string, string>? environment = null, string? evidenceDirectory = null, bool allowIncomplete = false)
    {
        evidenceDirectory ??= workingDirectory;
        Files.WriteNew(Path.Combine(evidenceDirectory, label + ".invocation.json"),
            new NativeProcessInvocation(Schema.Version, "process-invocation", executable, arguments, workingDirectory, timeout));
        ProcessStartInfo start = new(executable) {
            WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string key in start.Environment.Keys.Where(k => k.StartsWith("CARGO_", StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("RUST", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(key);
        foreach (var entry in environment ?? []) start.Environment[entry.Key] = entry.Value;
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw Invalid("Could not start " + executable);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync();
        bool timedOut = !process.WaitForExit(checked(timeout * 1000));
        if (timedOut) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
        string text = stdout.GetAwaiter().GetResult(), errors = stderr.GetAwaiter().GetResult();
        string log = Path.Combine(evidenceDirectory, label + ".log");
        File.WriteAllText(log, text + "\n" + errors);
        if (timedOut || process.ExitCode != 0 && !(allowIncomplete && process.ExitCode == 2 && !string.IsNullOrWhiteSpace(text)))
        {
            string detail = string.Join(" | ", errors.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).TakeLast(8));
            if (detail.Length > 1200) detail = detail[^1200..];
            throw Invalid(Path.GetFileName(executable) + (timedOut ? " timed out" : " failed (" + process.ExitCode + ")") +
                (detail.Length == 0 ? "" : ": " + detail) + "; see " + log);
        }
        return text;
    }

    private static InputException Invalid(string message) => new(ErrorCode.InvalidExecution, message);
}
