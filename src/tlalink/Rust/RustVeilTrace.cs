namespace TlaLink;

internal static class RustVeilTrace
{
    internal static RustTraceResult Check(string configPath, RustTraceAnalysis analysis, string output,
        int timeout, List<string> arguments, Dictionary<string, string> pins)
    {
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(analysis.Scope, pins);
        FormalTarget target = CorrespondenceInputs.Target(scope, analysis.Target, "veil");
        if (target.Inputs.Count != 1)
            throw Invalid("Rust Veil traces currently require one explicit model module.");
        VeilBackend.PinTools(pins, timeout);
        Directory.CreateDirectory(output);
        var native = VeilBackend.ExportGraph(target.Inputs[0], Path.Combine(output, "model"), timeout, pins,
            analysis.Parameters, analysis.StateLimit);
        if (native.Native.Module != analysis.Module) throw Invalid("Rust Veil model module differs from its analysis.");
        NativeLinkIndex index = VeilBackend.TraceIndex(target.Inputs[0], native.Native, pins, ImplementationLanguage.Rust);
        List<EventBinding> events = RustTrace.Events(index.Declarations, target);
        if (analysis.SourceAnalysis != null)
        {
            RustSourceResult source = RustSource.Check(analysis.SourceAnalysis, Path.Combine(output, "source"), timeout);
            _ = RustLinks.Resolve(source, index.Declarations, target);
            foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        }
        else if (index.Declarations.Any(d => d.Binding.Source != null))
            throw Invalid("Model-owned Rust selectors require source_analysis.");
        List<string> hidden = (target.HiddenActions ?? []).Select(h => h.Endpoint).ToList();
        if (hidden.Any(h => events.Any(e => e.Operator == h) ||
            native.Native.Declarations.Count(d => d.Kind == "action" && d.Name == h &&
                d.Parameters is not { Count: > 0 }) != 1))
            throw Invalid("Rust Veil hidden actions must be distinct declared nullary actions.");
        InstrumentManifest manifest = new(Schema.Version,
            Files.HashText(System.Text.Json.JsonSerializer.Serialize(new InstrumentationIdentity(pins, events), Files.Json)),
            pins, new(FilePaths.Comparer), events, RustExecution.Boundary);
        string manifestPath = Path.Combine(output, "bindings.json");
        Files.WriteNew(manifestPath, manifest);
        ExecutionReceipt execution = RustExecution.Run(analysis, manifestPath, Path.Combine(output, "execution"), timeout, arguments);
        string executionPath = Path.Combine(output, "execution", "execution.json");
        Execution.Validate(executionPath, manifestPath, execution.TracePath, pins);
        Files.Pin(pins, manifestPath, Files.Hash(manifestPath));
        Files.Pin(pins, execution.TracePath, execution.TraceSHA256);
        var trace = TraceDocuments.Read(execution.TracePath);
        Dictionary<string, VeilDeclaration> actions = native.Native.Declarations.Where(d => d.Kind == "action")
            .ToDictionary(d => d.Name, StringComparer.Ordinal);
        VeilTraceMatch matching = VeilTraceMatching.Search(native.Graph, manifest, trace, actions,
            hidden.ToHashSet(StringComparer.Ordinal), timeout, analysis.ProductStateLimit);
        List<Issue> issues = matching.Status == "rejected"
            ? [new(ErrorCode.TraceRejected, "The recorded Rust execution has no causal witness in the complete finite Veil graph.")]
            : matching.Status == "incomplete"
                ? [new(ErrorCode.InvalidTrace, "Rust Veil matching is incomplete: " + matching.IncompleteReason)] : [];
        RustTraceResult result = new(Schema.Version, "rust-trace-result", matching.Status,
            "finite-rust-trace-inclusion", configPath, Files.Hash(configPath), output, timeout, null, pins,
            StageEvidence.Seal(output, pins), issues, RustExecution.Boundary) {
            Veil = new(target.Inputs[0], trace.EventCount, native.Native, native.Graph, events, hidden, matching)
        };
        Files.WriteNew(Path.Combine(output, "result.json"), result);
        return result;
    }

    internal static List<Issue> Validate(RustTraceResult result, string directory, bool current)
    {
        try
        {
            RustVeilEvidence veil = result.Veil ?? throw Invalid("Rust Veil result lacks native evidence.");
            if (result.SchemaVersion != Schema.Version || result.Kind != "rust-trace-result" ||
                result.Validation != null || result.Status != veil.Matching.Status ||
                result.Claim != "finite-rust-trace-inclusion" || result.Boundary != RustExecution.Boundary)
                throw Invalid("Rust Veil result contradicts its recorded matcher.");
            string Input(string identity) => result.Fingerprints.TryGetValue(identity, out string? hash)
                ? StageEvidence.Archived(directory, hash) : throw Invalid("Missing Rust Veil input: " + identity);
            InstrumentManifest manifest = Instrumentation.ReadManifest(Input(Path.Combine(result.Directory, "bindings.json")));
            ExecutionReceipt execution = ProjectInputs.Read<ExecutionReceipt>(Input(Path.Combine(result.Directory, "execution", "execution.json")));
            var trace = TraceDocuments.Read(Input(execution.TracePath));
            RustTraceAnalysis analysis = ProjectInputs.Read<RustTraceAnalysis>(Input(result.Config));
            if (analysis.SchemaVersion != Schema.Version || analysis.Kind != "rust-trace-analysis" ||
                analysis.Backend != "veil" || analysis.Module != veil.Native.Module ||
                Files.Hash(Input(result.Config)) != result.ConfigSha256 ||
                Files.Hash(Input(Path.Combine(result.Directory, "bindings.json"))) != execution.ManifestSHA256 ||
                Files.Hash(Input(execution.TracePath)) != execution.TraceSHA256)
                throw Invalid("Rust Veil config, manifest and trace receipt disagree.");
            RustExecution.ValidateReceipt(execution, manifest, trace, Input);
            var capture = TraceDocuments.Read(Path.Combine(directory, "execution", "native-trace.json"));
            if (capture.Binaries.Count != 0 || Schema.Hash(capture with {
                Binaries = trace.Binaries, Runtime = trace.Runtime, Boundary = RustExecution.Boundary
            }) != Schema.Hash(trace))
                throw Invalid("Rust Veil trace does not preserve its native capture.");
            VeilNative native = ProjectInputs.Read<VeilNative>(Path.Combine(directory, "model", "native.json"));
            VeilGraph graph = ProjectInputs.Read<VeilGraph>(Path.Combine(directory, "model", "graph.json"));
            if (Schema.Hash(native) != Schema.Hash(veil.Native) || Schema.Hash(graph) != Schema.Hash(veil.Graph) ||
                Schema.Hash(manifest.Events) != Schema.Hash(veil.Events) || trace.EventCount != veil.EventCount)
                throw Invalid("Rust Veil native graph or event map differs from archived artifacts.");
            if (veil.Matching.Status == "conforms")
            {
                Dictionary<string, VeilDeclaration> actions = native.Declarations.Where(d => d.Kind == "action")
                    .ToDictionary(d => d.Name, StringComparer.Ordinal);
                if (!VeilTraceMatching.ValidateWitness(graph, manifest, trace, actions,
                    veil.Hidden.ToHashSet(StringComparer.Ordinal), veil.Matching))
                    throw Invalid("Rust Veil witness does not validate.");
            }
            else if (veil.Matching.Status == "rejected")
            {
                Dictionary<string, VeilDeclaration> actions = native.Declarations.Where(d => d.Kind == "action")
                    .ToDictionary(d => d.Name, StringComparer.Ordinal);
                VeilTraceMatch replay = VeilTraceMatching.Search(graph, manifest, trace, actions,
                    veil.Hidden.ToHashSet(StringComparer.Ordinal), result.TimeoutSeconds, analysis.ProductStateLimit);
                if (replay.Status != "rejected") throw Invalid("Archived Rust Veil graph does not reproduce the recorded rejection.");
            }
            if (current && execution.MissingBuildInputs.Any(p => File.Exists(p) || Directory.Exists(p)))
                return [new(ErrorCode.WorkflowEvidenceStale, "An absent Rust build input appeared.")];
            return [];
        }
        catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return [new(ErrorCode.WorkflowStageInconsistent, "Rust Veil evidence: " + error.Message)];
        }
    }

    private static InputException Invalid(string message) => new(ErrorCode.InvalidTrace, message);
}
