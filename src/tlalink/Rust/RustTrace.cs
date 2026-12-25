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
            TlcConfig = analysis.TlcConfig == null ? null : Resolve(analysis.TlcConfig), Sources = analysis.Sources.Select(Resolve).ToList(),
            ContextInputs = analysis.ContextInputs?.Select(Resolve).ToList(),
            SourceAnalysis = analysis.SourceAnalysis == null ? null : Resolve(analysis.SourceAnalysis),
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
        if (analysis.Backend is not ("tlc" or "veil") ||
            analysis.Backend == "tlc" && analysis.TlcConfig == null ||
            analysis.Backend == "veil" && (analysis.TlcConfig != null || string.IsNullOrWhiteSpace(analysis.Module) ||
                analysis.StateLimit is < 1 or > 100000 || analysis.ProductStateLimit is < 1 or > 1000000))
            throw Invalid("Rust traces require an explicit TLC config or Veil module and finite graph/product bounds.");
        foreach (string file in RustWorkspace.Inputs(analysis.CargoManifest, analysis.Sources, analysis.ContextInputs)
            .Concat(analysis.TlcConfig == null ? [] : [analysis.TlcConfig]))
            Files.Pin(pins, file, Files.Hash(file));
        RustExecution.PinTool(analysis.Cargo, pins); RustExecution.PinTool(analysis.Rustc, pins);
        if (analysis.SourceAnalysis != null)
        {
            RustSourceAnalysis source = RustSource.Load(analysis.SourceAnalysis, pins);
            if (!FilePaths.Comparer.Equals(source.CargoManifest, analysis.CargoManifest) ||
                !source.Sources.SequenceEqual(analysis.Sources, FilePaths.Comparer) ||
                !FilePaths.Comparer.Equals(source.Cargo.Path, analysis.Cargo.Path) ||
                !FilePaths.Comparer.Equals(source.Rustc.Path, analysis.Rustc.Path))
                throw Invalid("Rust source links and execution must use the same compiler/source context.");
        }
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(analysis.Scope, pins);
        _ = CorrespondenceInputs.Target(scope, analysis.Target, analysis.Backend == "tlc" ? "tla" : "veil");
        if (scope.Synchronization != null || scope.Omissions is { Count: > 0 })
            throw Invalid("Rust pilot does not support C# synchronization or omission rules.");
        return analysis;
    }

    public static int Run(CliOptions options)
    {
        if (options.Command == "read-rust")
            return StageEvidence.Read<RustTraceResult>(options, "rust-trace-result", Validate);
        RustTraceResult result = Check(FilePaths.Full(options.Required("config")), options.Optional("jar") is { } jar ? FilePaths.Full(jar) : "",
            FilePaths.Full(options.Required("output")), options.Timeout, options.Many("arg"));
        ProjectWorkflow.Render(result, options);
        return result.Status switch { "conforms" => 0, "rejected" => 1, _ => 2 };
    }

    public static RustTraceResult Check(string configPath, string jar, string output, int timeout, List<string> arguments)
    {
        configPath = FilePaths.Full(configPath); jar = jar.Length == 0 ? "" : FilePaths.Full(jar); output = FilePaths.Full(output);
        if (Directory.Exists(output) || File.Exists(output)) throw Invalid("Rust trace output must be new.");
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        RustTraceAnalysis analysis = Load(configPath, pins);
        Program.PinTool(pins);
        if (analysis.Backend == "veil") return RustVeilTrace.Check(configPath, analysis, output, timeout, arguments, pins);
        if (jar.Length == 0) throw Invalid("Rust TLC traces require --jar.");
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
        RustSourceResult? source = analysis.SourceAnalysis == null ? null :
            RustSource.Check(analysis.SourceAnalysis, Path.Combine(output, "source"), timeout);
        if (models.Declarations.Any(d => d.Binding.Source != null))
        {
            if (source == null) throw Invalid("Model-owned Rust selectors require source_analysis.");
            _ = RustLinks.Resolve(source, models.Declarations, target);
            foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        }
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
        TraceValidationResult validation = TraceValidation.Validate(manifestPath, execution.TracePath, analysis.TlcConfig!,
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
        List<FormalLinkDeclaration> states = selected.Where(d =>
            d.Captures is [CaptureAnnotation { Point: null, Type: not null, Guard: not null }]).ToList();
        foreach (FormalLinkDeclaration d in selected.Except(states))
        {
            if (string.IsNullOrWhiteSpace(d.Binding.Reason) ||
                d.Endpoint.Kind is not ("operator" or "action") || d.Exclusions is { Count: > 0 } ||
                d.Captures is not [CaptureAnnotation c] || c.Binding != d.Binding.Id ||
                c.Point == null || c.Classification != CaptureClassification.Transition ||
                c.Actor != "1" || c.Operation != "1" || c.Connection is not (null or "1") ||
                c.Entity != null ||
                c.Type != null || c.Hook != null || c.Units != null)
                throw Invalid("Rust captures require reasoned transitions with explicit scalar argument types.");
            List<string>? types = c.ArgumentTypes?.Select(t => t.ToString().ToLowerInvariant()).ToList();
            if (d.Arity != (types?.Count ?? 0) || (c.Arguments?.Count ?? 0) != (types?.Count ?? 0))
                throw Invalid("Rust action arity must match explicit typed capture arguments.");
            List<Observation> observations = [];
            foreach (string id in c.Observe ?? [])
            {
                FormalLinkDeclaration state = states.SingleOrDefault(s => s.Binding.Id == id)
                    ?? throw Invalid("Rust observation lacks a typed model/source binding: " + id);
                if (state.Arity != 0) throw Invalid("Rust observations currently require nullary model fields.");
                observations.Add(new(id, state.Endpoint.Name, state.Captures!.Single().Type!.Value.ToString().ToLowerInvariant()));
            }
            events.Add(new(target.Id, d.Binding.Id, d.Endpoint.Name, d.Arity, c.Point.Value.ToString().ToLowerInvariant(),
                "transition", observations, ArgumentTypes: types) {
                Binding = d.Binding.Id
            });
        }
        if (events.Count == 0) throw Invalid("Rust trace needs model-owned event captures.");
        return events;
    }

    public static List<Issue> Validate(RustTraceResult result, string directory, bool current)
    {
        if (result.Veil != null) return RustVeilTrace.Validate(result, directory, current);
        try
        {
            if (result.Validation == null) throw Invalid("Rust TLC result lacks native validation.");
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
                !(context.ContextInputs ?? []).SequenceEqual((analysis.ContextInputs ?? []).Select(Resolve), FilePaths.Comparer) ||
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
