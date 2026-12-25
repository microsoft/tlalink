using System.Text.Json;
using TlaLink.Runtime;

namespace TlaLink;

public static class RustTrace
{
    public static RustTraceAnalysis Load(string path, Dictionary<string, string> pins)
    {
        path = FilePaths.Full(path);
        RustTraceAnalysis analysis = JsonSerializer.Deserialize<RustTraceAnalysis>(Files.ReadPinned(path, pins), ProjectInputs.Json)
            ?? throw Invalid("Empty Rust trace analysis.");
        if (analysis.SchemaVersion != Schema.Version || analysis.Kind != "rust-trace-analysis" ||
            analysis.Sources.Count is < 1 or > 1000 || string.IsNullOrWhiteSpace(analysis.Binary) ||
            analysis.Binary.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw Invalid("Expected current rust-trace-analysis with explicit sources and one binary name.");
        string root = Path.GetDirectoryName(path)!;
        string Resolve(string p) => FilePaths.Full(p, root);
        analysis = analysis with {
            Scope = Resolve(analysis.Scope), CargoManifest = Resolve(analysis.CargoManifest),
            TlcConfig = Resolve(analysis.TlcConfig), Sources = analysis.Sources.Select(Resolve).ToList(),
            Cargo = analysis.Cargo with { Path = Resolve(analysis.Cargo.Path) },
            Rustc = analysis.Rustc with { Path = Resolve(analysis.Rustc.Path) }
        };
        if (Path.GetFileName(analysis.CargoManifest) != "Cargo.toml" ||
            analysis.Sources.Distinct(FilePaths.Comparer).Count() != analysis.Sources.Count)
            throw Invalid("Rust execution needs Cargo.toml and distinct explicitly selected Rust sources.");
        foreach (string source in analysis.Sources)
        {
            if (Path.GetExtension(source) != ".rs") throw Invalid("Rust sources must be explicit .rs files.");
            _ = ProjectAcceptance.SafePath(Path.GetDirectoryName(analysis.CargoManifest)!,
                Path.GetRelativePath(Path.GetDirectoryName(analysis.CargoManifest)!, source));
        }
        foreach (string file in analysis.Sources.Append(analysis.CargoManifest)
            .Append(Path.Combine(Path.GetDirectoryName(analysis.CargoManifest)!, "Cargo.lock")).Append(analysis.TlcConfig))
            Files.Pin(pins, file, Files.Hash(file));
        RustExecution.PinTool(analysis.Cargo, pins); RustExecution.PinTool(analysis.Rustc, pins);
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(analysis.Scope, pins);
        _ = CorrespondenceInputs.Target(scope, analysis.Target, "tla");
        if (scope.Synchronization != null || scope.Omissions is { Count: > 0 })
            throw Invalid("Rust pilot does not support C# synchronization or omission rules.");
        return analysis;
    }

    public static int Run(CliOptions options)
    {
        if (options.Command == "read-rust")
            return StageEvidence.Read<RustTraceResult>(options, "rust-trace-result", Validate);
        RustTraceResult result = Check(FilePaths.Full(options.Required("config")), FilePaths.Full(options.Required("jar")),
            FilePaths.Full(options.Required("output")), options.Timeout, options.Many("arg"));
        ProjectWorkflow.Render(result, options);
        return result.Status switch { "conforms" => 0, "rejected" => 1, _ => 2 };
    }

    public static RustTraceResult Check(string configPath, string jar, string output, int timeout, List<string> arguments)
    {
        configPath = FilePaths.Full(configPath); jar = FilePaths.Full(jar); output = FilePaths.Full(output);
        if (Directory.Exists(output) || File.Exists(output)) throw Invalid("Rust trace output must be new.");
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        RustTraceAnalysis analysis = Load(configPath, pins);
        Program.PinTool(pins);
        string adapter = Path.Combine(AppContext.BaseDirectory, "TlaIndex.java");
        Files.Pin(pins, adapter, Files.Hash(adapter));
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(analysis.Scope, pins);
        FormalTarget target = CorrespondenceInputs.Target(scope, analysis.Target, "tla");
        ModelScope models = ModelScope.Load(target.Inputs, jar, timeout, implementationLanguage: ImplementationLanguage.Rust);
        foreach (var pin in models.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        if (models.Documents.Count != 1 || models.Diagnostics.Any(d => d.Severity == "error" ||
            d.Is(ErrorCode.StaleTranslation, ErrorCode.ToolFailure)))
            throw Invalid("Rust trace requires one successfully parsed, fresh TLA+ model: " +
                string.Join("; ", models.Diagnostics.Take(8).Select(d => d.Code + ": " + d.Message)));
        List<EventBinding> events = Events(models.Declarations, target);
        InstrumentManifest manifest = new(Schema.Version,
            Files.HashText(JsonSerializer.Serialize(new InstrumentationIdentity(pins, events), Files.Json)),
            pins, new(FilePaths.Comparer), events, RustExecution.Boundary);
        Directory.CreateDirectory(output);
        string manifestPath = Path.Combine(output, "bindings.json");
        Files.WriteNew(manifestPath, manifest);
        ExecutionReceipt execution = RustExecution.Run(analysis, manifestPath, Path.Combine(output, "execution"), timeout, arguments);
        models.BindManifest(manifest, scope);
        if (models.Diagnostics.Any(d => d.Severity == "error")) throw Invalid("Rust event mappings do not match formal declarations.");
        TlaDocument document = models.Documents.Single();
        TraceValidationResult validation = TraceValidation.Validate(manifestPath, execution.TracePath, analysis.TlcConfig,
            document.Path, document.Module, document.Variables.ToList(), models.Bindings, pins, jar,
            Path.Combine(output, "validation"), timeout, "Init", "Next", Path.Combine(output, "execution", "execution.json"));
        RustTraceResult result = new(Schema.Version, "rust-trace-result", validation.Status,
            "finite-rust-trace-inclusion", configPath, Files.Hash(configPath), output, timeout,
            validation, validation.Fingerprints, StageEvidence.Seal(output, validation.Fingerprints),
            validation.Diagnostics, RustExecution.Boundary);
        Files.WriteNew(Path.Combine(output, "result.json"), result);
        return result;
    }

    internal static List<EventBinding> Events(List<FormalLinkDeclaration> declarations, FormalTarget target)
    {
        List<FormalLinkDeclaration> selected = declarations.Where(d => Markup.Name(d.Binding.Id).Alias == target.Id).ToList();
        if (!selected.Select(d => d.Binding.Id).Order(StringComparer.Ordinal)
            .SequenceEqual(target.RequiredBindings!.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            throw Invalid("Rust model declarations must exactly match required_bindings.");
        List<EventBinding> events = [];
        foreach (FormalLinkDeclaration d in selected)
        {
            if (d.Binding.Source != null || string.IsNullOrWhiteSpace(d.Binding.Reason) ||
                d.Arity != 0 || d.Endpoint.Kind != "operator" || d.Exclusions is { Count: > 0 } ||
                d.Captures is not [CaptureAnnotation c] || c.Binding != d.Binding.Id ||
                c.Point != CapturePoint.Commit || c.Classification != CaptureClassification.Transition ||
                c.Actor != "1" || c.Operation != "1" || c.Connection is not (null or "1") ||
                c.Arguments != null || c.Observe != null || c.Guard != null || c.Entity != null ||
                c.Type != null || c.Hook != null || c.Units != null)
                throw Invalid("Rust model captures require reasoned manual zero-argument commit transitions; source resolution and other captures are unsupported.");
            events.Add(new(target.Id, d.Binding.Id, d.Endpoint.Name, 0, "commit", "transition", []) {
                Binding = d.Binding.Id
            });
        }
        if (events.Count == 0) throw Invalid("Rust trace needs model-owned event captures.");
        return events;
    }

    public static List<Issue> Validate(RustTraceResult result, string directory, bool current)
    {
        try
        {
            string Input(string identity) => result.Fingerprints.TryGetValue(identity, out string? hash)
                ? StageEvidence.Archived(directory, hash) : throw Invalid("Missing Rust evidence input: " + identity);
            string manifestPath = Path.Combine(result.Directory, "bindings.json");
            string executionPath = Path.Combine(result.Directory, "execution", "execution.json");
            InstrumentManifest manifest = Instrumentation.ReadManifest(Input(manifestPath));
            ExecutionReceipt execution = ProjectInputs.Read<ExecutionReceipt>(Input(executionPath));
            TraceEnvelope trace = TraceDocuments.Read(Input(execution.TracePath));
            RustTraceAnalysis analysis = ProjectInputs.Read<RustTraceAnalysis>(Input(result.Config));
            string Resolve(string path) => FilePaths.Full(path, Path.GetDirectoryName(result.Config)!);
            List<string> sources = analysis.Sources.Select(Resolve).ToList();
            if (result.Kind != "rust-trace-result" || result.SchemaVersion != Schema.Version ||
                analysis.SchemaVersion != Schema.Version || analysis.Kind != "rust-trace-analysis" ||
                result.Claim != "finite-rust-trace-inclusion" || result.Boundary != RustExecution.Boundary ||
                result.ConfigSha256 != Files.Hash(Input(result.Config)) ||
                execution.ManifestSHA256 != Files.Hash(Input(manifestPath)) ||
                execution.TraceSHA256 != Files.Hash(Input(execution.TracePath)) ||
                !execution.CompileInputs.Keys.Order(FilePaths.Comparer).SequenceEqual(sources.Order(FilePaths.Comparer), FilePaths.Comparer) ||
                execution.Rust is not { } context || context.Cargo != Resolve(analysis.Cargo.Path) ||
                context.Rustc != Resolve(analysis.Rustc.Path) || context.CargoManifest != Resolve(analysis.CargoManifest) ||
                context.BinaryName != analysis.Binary ||
                execution.BuildInputs.GetValueOrDefault(context.Cargo) != analysis.Cargo.Sha256.ToLowerInvariant() ||
                execution.BuildInputs.GetValueOrDefault(context.Rustc) != analysis.Rustc.Sha256.ToLowerInvariant())
                throw Invalid("Rust result differs from its archived analysis and execution inputs.");
            RustExecution.ValidateReceipt(execution, manifest, trace, Input);
            TraceEnvelope native = TraceDocuments.Read(Path.Combine(directory, "execution", "native-trace.json"));
            if (!native.Complete || native.Binaries.Count != 0 ||
                Schema.Hash(native with { Runtime = context.Version, Binaries = trace.Binaries, Boundary = RustExecution.Boundary }) != Schema.Hash(trace))
                throw Invalid("Rust trace does not preserve the native capture.");
            TraceValidationResult validation = ProjectInputs.Read<TraceValidationResult>(Path.Combine(directory, "validation", "result.json"));
            string log = Path.Combine(directory, "validation", "TLC.log");
            if (Schema.Hash(validation) != Schema.Hash(result.Validation) ||
                validation.Kind != "trace-validation" || validation.SchemaVersion != Schema.Version ||
                validation.Command != "validate-trace" ||
                validation.Status != result.Status || validation.BindingId != manifest.BindingId ||
                validation.EventCount != trace.EventCount || validation.TimeoutSeconds != result.TimeoutSeconds ||
                validation.RequestedResources != null || validation.Resources != TlcResources.Effective("trace", null) ||
                Schema.Hash(validation.Fingerprints) != Schema.Hash(result.Fingerprints) ||
                validation.LogSHA256 != Files.Hash(log) ||
                validation.WrapperSHA256 != Files.Hash(Path.Combine(directory, "validation", "TlaLinkTraceCheck.tla")) ||
                validation.ConfigSHA256 != Files.Hash(Path.Combine(directory, "validation", "trace.cfg")) ||
                TraceValidation.Classify(Files.Read(log), validation.ExitCode, validation.TimedOut) != validation.Status ||
                !result.Diagnostics.SequenceEqual(validation.Diagnostics))
                throw Invalid("Rust trace result contradicts its native TLC evidence.");
            if (current && !context.LibraryInputs.SequenceEqual(RustExecution.LibraryInputs(context.Sysroot, context.TargetLibraryDirectory), FilePaths.Comparer))
                return [new(ErrorCode.WorkflowEvidenceStale, "Rust compiler/runtime library inventory changed.")];
            if (current && execution.MissingBuildInputs.Any(p => File.Exists(p) || System.IO.Directory.Exists(p)))
                return [new(ErrorCode.WorkflowEvidenceStale, "An absent Rust build configuration appeared.")];
            return [];
        }
        catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [new(ErrorCode.WorkflowStageInconsistent, "Rust evidence: " + error.Message)];
        }
    }

    private static InputException Invalid(string message) => new(ErrorCode.InvalidWorkflowInput, message);
}
