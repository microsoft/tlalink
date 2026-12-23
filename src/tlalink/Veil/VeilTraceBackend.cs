using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TlaLink.Runtime;

namespace TlaLink;

public sealed record VeilTraceAnalysis(int SchemaVersion, string Kind, string Scope, string Target,
    List<string> Sources, string Module, Dictionary<string, string>? Parameters = null, int StateLimit = 10000);

public sealed record VeilTraceResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Directory, string Config, string ConfigSha256, int TimeoutSeconds, string Model,
    string Manifest, string Trace, string Execution, int EventCount, int StateCount,
    List<string> Bindings, List<string> ObservedBindings, List<string> HiddenActions, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary)
    : IAnalysisResult, IArtifactEvidence
{
    public List<VeilViewMapping> Views { get; init; } = [];
}

public sealed record VeilViewMapping(string Instance, string KindInstance, string Model, string PrimitiveKind,
    List<StateObservationField> Fields);

internal static class VeilTraceBackend
{
    private const string Boundary =
        "One captured C# run has a causal-order-compatible path in the complete bounded native Veil graph; " +
        "explicit hidden actions only. Primitive snapshots are one consistent view after a site, not an exact " +
        "post-state under concurrency. Invoke-only captures do not observe completion; missing handoff and " +
        "primitive-lock edges, general C# refinement and fairness remain outside this claim.";
    private const string RejectionMessage = "No complete causal Veil witness exists in the finite native graph.";
    private static InputException Invalid(string message) => new(ErrorCode.InvalidTrace, message);

    internal static VeilTraceAnalysis Load(string path, Dictionary<string, string> pins)
    {
        VeilTraceAnalysis config = ProjectInputs.Read<VeilTraceAnalysis>(path);
        Files.Pin(pins, path, Files.Hash(path));
        CheckConfig(config);
        string scope = ProjectInputs.Resolve(path, config.Scope);
        _ = CorrespondenceInputs.Target(CorrespondenceInputs.Load(scope, pins), config.Target, "veil");
        List<string> sources = config.Sources.Select(s => ProjectInputs.Resolve(path, s)).ToList();
        if (sources.Any(s => Path.GetExtension(s) != ".cs") ||
            sources.Distinct(FilePaths.Comparer).Count() != sources.Count)
            throw Invalid("Veil trace requires distinct C# sources.");
        foreach (string source in sources) Files.Pin(pins, source, Files.Hash(source));
        return config with { Scope = scope, Sources = sources };
    }

    private static void CheckConfig(VeilTraceAnalysis config)
    {
        if (config.SchemaVersion != Schema.Version || config.Kind != "veil-trace-analysis" ||
            string.IsNullOrWhiteSpace(config.Module) || string.IsNullOrWhiteSpace(config.Target) ||
            string.IsNullOrWhiteSpace(config.Scope) || config.Sources.Count is < 1 or > 1000 ||
            config.Sources.Any(string.IsNullOrWhiteSpace) ||
            config.StateLimit is < 1 or > 100000 || config.Parameters?.Any(p =>
                !System.Text.RegularExpressions.Regex.IsMatch(p.Key, @"\A[A-Za-z_][A-Za-z_0-9]*\z") ||
                !System.Text.RegularExpressions.Regex.IsMatch(p.Value, @"\A(true|false|0|[1-9][0-9]*|Fin [1-9][0-9]*)\z")) == true)
            throw Invalid("Veil trace requires an explicit module, source list, finite parameters and state limit.");
    }

    private static (FormalTarget Target, string Model, CorrespondenceConfiguration Scope) Target(
        VeilTraceAnalysis config, Dictionary<string, string> pins)
    {
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(config.Scope, pins);
        FormalTarget target = CorrespondenceInputs.Target(scope, config.Target, "veil");
        return (target, target.Inputs[0], scope);
    }

    private static (List<ModelBinding> Models, List<Issue> Issues, CSharpScope Source) Bind(
        VeilTraceAnalysis config, CorrespondenceConfiguration scope, NativeLinkIndex links,
        Dictionary<string, string> pins, IEnumerable<string> references, IEnumerable<string>? defines, string language)
    {
        CSharpScope source = CSharpScope.Parse(config.Sources, references, defines, languageVersion: language);
        source.RequireCompilable();
        List<Issue> issues = [];
        List<string> required = CorrespondenceInputs.Target(scope, config.Target, "veil").RequiredBindings!;
        if (!links.Declarations.Select(l => l.Binding.Id).Order(StringComparer.Ordinal)
            .SequenceEqual(required.Order(StringComparer.Ordinal)))
            throw Invalid("Veil trace bindings must match the selected correspondence scope.");
        List<ModelBinding> models = FormalCorrespondence.Match(source, links.Declarations, config.Target,
            required, issues).Select(p => new ModelBinding(config.Target, p.Implementation.Tag,
                p.Specification.Endpoint, p.Specification.Arity)).ToList();
        source.ApplyCorrespondence(scope);
        source.SelectedTargets = new(StringComparer.Ordinal) { config.Target };
        issues.AddRange(source.Diagnostics);
        foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        return (models, issues, source);
    }

    private static HashSet<string> Hidden(FormalTarget target, VeilNative native, NativeLinkIndex links)
    {
        HashSet<string> visible = links.Declarations.Where(l => l.Captures is { Count: > 0 })
            .Select(l => l.Endpoint.Name).ToHashSet(StringComparer.Ordinal);
        HashSet<string> hidden = new(StringComparer.Ordinal);
        foreach (HiddenModelAction action in target.HiddenActions ?? [])
        {
            if (string.IsNullOrWhiteSpace(action.Reason) || !hidden.Add(action.Endpoint) ||
                visible.Contains(action.Endpoint) ||
                native.Declarations.Count(d => d.Kind == "action" && d.Name == action.Endpoint) != 1)
                throw Invalid("Hidden Veil actions require unique native actions, reasons and no visible capture.");
        }
        return hidden;
    }

    private static string Projection(IReadOnlyList<VeilViewMapping> mappings)
    {
        static string Member(string name)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
                throw Invalid("Native Veil state projection requires an ASCII identifier: " + name);
            return name;
        }
        return "Lean.Json.mkObj [" + string.Join(", ", mappings.Select(instance =>
            "(" + JsonSerializer.Serialize(instance.Instance) + ", Lean.Json.mkObj [" +
            string.Join(", ", instance.Fields.Select(field =>
                "(" + JsonSerializer.Serialize(field.Name) + ", Lean.toJson (" +
                Member(instance.KindInstance) + "." + ViewName(instance.PrimitiveKind, Member(field.Name)) +
                " state." + Member(instance.Model) + "))")) + "])")) + "]";
    }

    private static string ViewName(string kind, string field) =>
        kind is "register" or "latch" or "once" ? "view" :
            "view" + char.ToUpperInvariant(field[0]) + field[1..];

    private static List<VeilViewMapping> PrepareViews(
        VeilTraceAnalysis config, CorrespondenceConfiguration scope, string model, string work,
        Dictionary<string, string> pins, int timeout, IEnumerable<string> references,
        IEnumerable<string>? defines, string language)
    {
        List<string> declared = scope.Synchronization?.Primitives ?? [];
        if (declared.Count == 0) return [];
        List<string> ids = declared.Select(path => Primitives.Load(
            FilePaths.Full(path, Path.GetDirectoryName(config.Scope)!), pins).Id).ToList();
        List<SelectedPrimitive> primitives = Primitives.SelectVeilScope(config.Scope, ids);
        _ = VeilPrimitiveKinds.Prepare(config.Scope, ids, work, pins,
            CorrespondenceInputs.Target(scope, config.Target, "veil").Inputs.Skip(1));
        NativeLinkIndex native = VeilBackend.Index(model, work, timeout, pins);
        List<VeilPrimitiveInstance> instances = VeilPrimitiveInstances.Parse(model,
            Files.ReadPinned(model, pins), native.Spans);
        CSharpScope source = CSharpScope.Parse(config.Sources, references, defines, languageVersion: language);
        source.RequireCompilable();
        PrimitiveStateCapture? capture = PrimitiveStateCapture.LoadVeil(config.Scope, scope, instances, source);
        foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        foreach (var pin in capture?.Pins ?? []) Files.Pin(pins, pin.Key, pin.Value);
        List<VeilViewMapping> mappings = [];
        IEnumerable<CapturedInstance> selected = capture?.Instances.Values ?? Enumerable.Empty<CapturedInstance>();
        foreach (CapturedInstance instance in selected.OrderBy(i => i.Instance.Id, StringComparer.Ordinal))
        {
            SelectedPrimitive primitive = primitives.Single(p => p.Primitive.Id == instance.Primitive.Id);
            string module = Path.GetFileNameWithoutExtension(primitive.Module);
            if (instance.Instance.KindInstance != module ||
                native.Spans.Count(d => d.Endpoint.Kind == "state" && d.Endpoint.Name == instance.Instance.Model) != 1)
                throw Invalid("Veil trace primitive instance must use a declared imported kind state field.");
            mappings.Add(new(instance.Instance.Id, module, instance.Instance.Model,
                primitive.Primitive.PrimitiveKind, instance.Mapping.Select(f =>
                    new StateObservationField(f.Field, f.Type)).ToList()));
        }
        if (instances.Count != mappings.Count)
            throw Invalid("Every Veil trace instance must have a resolved primitive state mapping and source field.");
        return mappings;
    }

    private static void CheckArchivedViews(VeilTraceResult result,
        CorrespondenceConfiguration scope, NativeLinkIndex links, InstrumentManifest manifest,
        Func<string, string> archived, string toolDirectory)
    {
        VeilTraceAnalysis analysis = ProjectInputs.Read<VeilTraceAnalysis>(archived(result.Config));
        string scopePath = ProjectInputs.Resolve(result.Config, analysis.Scope);
        CSharpCompilation? compilation = null;
        if (result.Views.Count > 0)
        {
            string encoded = result.Fingerprints.GetValueOrDefault("tool:csharp-references")
                ?? throw Invalid("Archived Veil view checks need the recorded compiler references.");
            List<string> references = JsonSerializer.Deserialize<List<string>>(encoded, Files.Json)
                ?? throw Invalid("Invalid archived C# reference list.");
            CSharpParseOptions options = new(CSharpLanguages.Parse(CSharpLanguages.Archived(result.Fingerprints)),
                preprocessorSymbols: result.Fingerprints.GetValueOrDefault("compiler:defines", "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries));
            compilation = CSharpCompilation.Create("TlaLink.ArchivedVeilViews",
                analysis.Sources.Select(s => ProjectInputs.Resolve(result.Config, s)).Select(path =>
                    CSharpSyntaxTree.ParseText(Files.Read(archived(path)), options, path)),
                references.Select(reference => MetadataReference.CreateFromImage(File.ReadAllBytes(archived(reference)))),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        }
        Dictionary<string, (PrimitiveManifest Manifest, string Path)> primitives = new(StringComparer.Ordinal);
        foreach (string selected in scope.Synchronization?.Primitives ?? [])
        {
            string manifestPath = ProjectInputs.Resolve(scopePath, selected);
            PrimitiveManifest primitive = ProjectInputs.Read<PrimitiveManifest>(archived(manifestPath));
            if (primitive.SchemaVersion != Schema.Version || primitive.Kind != "primitive" ||
                string.IsNullOrWhiteSpace(primitive.PrimitiveKind) ||
                primitive.PrimitiveKind.Split('-').Any(string.IsNullOrEmpty))
                throw Invalid("Archived Veil primitive manifest is invalid.");
            string module = primitive.PrimitiveKind == "custom"
                ? Path.GetFileNameWithoutExtension(ProjectInputs.Resolve(manifestPath,
                    primitive.Module ?? throw Invalid("A custom Veil primitive needs its declared module.")))
                : "TlaLink" + string.Concat(primitive.PrimitiveKind.Split('-')
                    .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
            if (!primitives.TryAdd(module, (primitive, manifestPath)))
                throw Invalid("Duplicate archived Veil primitive module.");
            string modulePath = primitive.PrimitiveKind == "custom"
                ? ProjectInputs.Resolve(manifestPath, primitive.Module!)
                : Path.Combine(toolDirectory, "veil-primitives", module + ".lean");
            _ = archived(modulePath);
        }
        string model = archived(result.Model);
        List<VeilPrimitiveInstance> instances = VeilPrimitiveInstances.Parse(model, Files.Read(model), links.Spans);
        if (result.Views.Count != instances.Count ||
            result.Views.Select(v => v.Instance).Distinct(StringComparer.Ordinal).Count() != result.Views.Count ||
            !result.Views.Select(v => v.Instance).SequenceEqual(
                result.Views.Select(v => v.Instance).Order(StringComparer.Ordinal)))
            throw Invalid("Archived Veil native projections differ from declared instances.");
        foreach (VeilViewMapping mapping in result.Views)
        {
            VeilPrimitiveInstance instance = instances.SingleOrDefault(i => i.Instance.Id == mapping.Instance)
                ?? throw Invalid("Missing authored Veil primitive instance: " + mapping.Instance);
            if (mapping.KindInstance != instance.Instance.KindInstance ||
                mapping.Model != instance.Instance.Model ||
                !primitives.TryGetValue(mapping.KindInstance, out var selected) ||
                mapping.PrimitiveKind != selected.Manifest.PrimitiveKind || selected.Manifest.StateMapping == null ||
                mapping.Fields.Count != selected.Manifest.StateMapping.Count ||
                !mapping.Fields.Select(f => f.Name).SequenceEqual(
                    mapping.Fields.Select(f => f.Name).Order(StringComparer.Ordinal)) ||
                !mapping.Fields.Select(f => f.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(selected.Manifest.StateMapping.Keys.Order(StringComparer.Ordinal)) ||
                mapping.Fields.Any(f => f.Type is not ("int" or "bool" or "string")))
                throw Invalid("Archived Veil view field differs from its typed primitive state mapping.");
            List<INamedTypeSymbol> types = DocumentationCommentId
                .GetSymbolsForDeclarationId(selected.Manifest.Type, compilation!).OfType<INamedTypeSymbol>().ToList();
            List<IFieldSymbol> sourceFields = DocumentationCommentId
                .GetSymbolsForDeclarationId(instance.Instance.Field, compilation!).OfType<IFieldSymbol>().ToList();
            if (types is not [INamedTypeSymbol type] || sourceFields is not [IFieldSymbol sourceField] ||
                !SymbolEqualityComparer.Default.Equals(sourceField.Type.OriginalDefinition, type.OriginalDefinition) ||
                type.DeclaringSyntaxReferences.Length == 0 ||
                type.DeclaringSyntaxReferences.Any(r =>
                    !selected.Manifest.Sources.Select(s => ProjectInputs.Resolve(selected.Path, s))
                        .Contains(r.SyntaxTree.FilePath, FilePaths.Comparer)) ||
                !PrimitiveStateMapping.Check(compilation!, type, selected.Manifest)
                    .Select(f => new StateObservationField(f.Field, f.Type)).SequenceEqual(mapping.Fields))
                throw Invalid("Archived Veil primitive state mapping differs from the pinned C# compiler context.");
        }
        foreach (StateObservation snapshot in manifest.Events.SelectMany(e => e.States ?? []))
        {
            VeilViewMapping mapping = result.Views.SingleOrDefault(v => v.Instance == snapshot.Instance)
                ?? throw Invalid("Captured Veil snapshot has no native view projection.");
            if (snapshot.KindInstance != mapping.KindInstance || snapshot.Model != mapping.Model ||
                !snapshot.Fields.SequenceEqual(mapping.Fields))
                throw Invalid("Captured Veil snapshot differs from its native projection.");
        }
    }

    private static void CheckGraphViews(VeilGraph graph, IReadOnlyList<VeilViewMapping> mappings)
    {
        if (graph.Views?.Count != graph.States.Count) throw Invalid("Native Veil graph lacks complete state views.");
        foreach (JsonElement view in graph.Views)
        {
            if (view.ValueKind != JsonValueKind.Object || view.EnumerateObject().Count() != mappings.Count)
                throw Invalid("Native Veil graph view instance count disagrees with its projection.");
            foreach (VeilViewMapping instance in mappings)
            {
                if (!view.TryGetProperty(instance.Instance, out JsonElement fields) ||
                    fields.ValueKind != JsonValueKind.Object ||
                    fields.EnumerateObject().Count() != instance.Fields.Count)
                    throw Invalid("Native Veil graph view differs from selected primitive fields.");
                foreach (StateObservationField field in instance.Fields)
                {
                    if (!fields.TryGetProperty(field.Name, out JsonElement value) ||
                        !(field.Type switch {
                            "int" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
                            "bool" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                            "string" => value.ValueKind == JsonValueKind.String,
                            _ => false
                        }))
                        throw Invalid("Native Veil graph view has an unsupported typed scalar: " + field.Name);
                }
            }
        }
    }

    private static void RequireSnapshots(InstrumentManifest manifest, IReadOnlyList<VeilViewMapping> mappings)
    {
        foreach (VeilViewMapping mapping in mappings)
            if (!manifest.Events.Any(e => e.States?.Any(s => s.Instance == mapping.Instance &&
                s.KindInstance == mapping.KindInstance && s.Model == mapping.Model &&
                s.Fields.SequenceEqual(mapping.Fields)) == true))
                throw Invalid("A declared Veil primitive state mapping has no matching bound-site snapshot: " +
                    mapping.Instance);
    }

    internal static int Run(CliOptions options)
    {
        if (options.Command == "read-veil-trace")
            return StageEvidence.Read<VeilTraceResult>(options, "veil-trace-result", Validate);
        string path = FilePaths.Full(options.Required("config"));
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        VeilTraceAnalysis config = Load(path, pins);
        var (target, model, scope) = Target(config, pins);
        Program.PinTool(pins);
        VeilBackend.PinTools(pins, options.Timeout);
        string output = FilePaths.Full(options.Required("output"));
        if (Directory.Exists(output) || File.Exists(output))
            throw Invalid("Veil trace output must be new.");
        if (options.Command == "instrument-veil")
        {
            List<VeilViewMapping> instrumentViews = PrepareViews(config, scope, model, Path.Combine(output, "preflight"),
                pins, options.Timeout, options.Many("reference"),
                options.Has("define") ? options.Many("define") : null,
                options.Get("language-version", CSharpLanguages.Default));
            var native = VeilBackend.ExportGraph(model, Path.Combine(output, "native"), options.Timeout,
                pins, config.Parameters, config.StateLimit, Projection(instrumentViews),
                scope.Synchronization?.Primitives is { Count: > 0 } || target.Inputs.Count > 1 ? config.Scope : null);
            if (native.Native.Module != config.Module) throw Invalid("Veil module identity disagrees with the trace config.");
            NativeLinkIndex links = VeilBackend.TraceIndex(model, native.Native, pins);
            if (VeilPrimitiveInstances.Parse(model, Files.ReadPinned(model, pins), links.Spans).Count != instrumentViews.Count)
                throw Invalid("Every Veil trace instance needs an explicitly selected primitive state mapping.");
            _ = Hidden(target, native.Native, links);
            var (models, bindingIssues, source) = Bind(config, scope, links, pins, options.Many("reference"),
                options.Has("define") ? options.Many("define") : null,
                options.Get("language-version", CSharpLanguages.Default));
            List<VeilPrimitiveInstance> instances = VeilPrimitiveInstances.Parse(model,
                Files.ReadPinned(model, pins), links.Spans);
            PrimitiveStateCapture? capture = PrimitiveStateCapture.LoadVeil(config.Scope, scope,
                instances, source);
            foreach (var pin in capture?.Pins ?? []) Files.Pin(pins, pin.Key, pin.Value);
            Packet packet = Review.Build("instrument-veil", source, models, bindingIssues, pins, inventory: links.Spans.Select(s => s.Endpoint));
            InstrumentManifest manifest = Instrumentation.Generate(source, models, packet,
                Path.Combine(output, "generated"), capture, nativeArgumentsOnly: true);
            RequireSnapshots(manifest, instrumentViews);
            ProjectWorkflow.Render(manifest, options);
            return 0;
        }
        if (options.Command != "validate-veil-trace") throw Invalid("Unsupported Veil trace command.");
        string manifestPath = FilePaths.Full(options.Required("manifest"));
        string tracePath = FilePaths.Full(options.Required("trace"));
        string executionPath = FilePaths.Full(options.Required("execution"));
        InstrumentManifest bindings = Instrumentation.ReadManifest(manifestPath);
        TraceEnvelope trace = TraceDocuments.Read(tracePath);
        foreach (var pin in bindings.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        foreach (var pin in bindings.GeneratedFiles) Files.Pin(pins, pin.Key, pin.Value);
        foreach (string file in new[] { manifestPath, tracePath }) Files.Pin(pins, file, Files.Hash(file));
        Execution.Validate(executionPath, manifestPath, tracePath, pins);
        List<VeilViewMapping> views = PrepareViews(config, scope, model, Path.Combine(output, "preflight"),
            pins, options.Timeout, options.Many("reference"),
            options.Has("define") ? options.Many("define") : null,
            options.Get("language-version", CSharpLanguages.Default));
        RequireSnapshots(bindings, views);
        var extracted = VeilBackend.ExportGraph(model, output, options.Timeout, pins, config.Parameters,
            config.StateLimit, Projection(views),
            scope.Synchronization?.Primitives is { Count: > 0 } || target.Inputs.Count > 1 ? config.Scope : null);
        if (extracted.Native.Module != config.Module ||
            extracted.Native.Declarations.Any(d => d.Kind is "trusted" or "assumption" or "state_constraint" or "other") ||
            extracted.Native.Declarations.Count(d => d.Kind == "initializer") != 1)
            throw Invalid("Veil trace requires one initializer and no assumptions, trusted properties or state constraints.");
        CheckGraphViews(extracted.Graph, views);
        NativeLinkIndex indexed = VeilBackend.TraceIndex(model, extracted.Native, pins);
        if (VeilPrimitiveInstances.Parse(model, Files.ReadPinned(model, pins), indexed.Spans).Count != views.Count)
            throw Invalid("Every Veil trace instance needs an explicitly selected primitive state mapping.");
        HashSet<string> hiddenActions = Hidden(target, extracted.Native, indexed);
        var (matched, issues, _) = Bind(config, scope, indexed, pins, options.Many("reference"),
            options.Has("define") ? options.Many("define") : null,
            options.Get("language-version", CSharpLanguages.Default));
        if (issues.Any(i => i.Severity == "error") ||
            bindings.Events.Any(e => e.Model != config.Target || !matched.Any(m =>
                m.Tag.Kind == "step" && m.Tag.Identity == e.Step && m.Endpoint.Name == e.Operator &&
                m.Arity == e.Arity && m.Tag.Options.GetValueOrDefault("point") == e.Point)) ||
            bindings.Fingerprints.Any(p => !pins.TryGetValue(p.Key, out string? value) || value != p.Value))
            throw Invalid("Veil trace manifest differs from the pinned model and source correspondence.");
        Dictionary<string, VeilDeclaration> actions = extracted.Native.Declarations
            .Where(d => d.Kind == "action").ToDictionary(d => d.Name, StringComparer.Ordinal);
        bool witness = VeilTraceMatching.Match(extracted.Graph, bindings, trace, actions, hiddenActions, options.Timeout);
        string status = witness ? "conforms" : "rejected";
        if (!witness) issues.Add(new(ErrorCode.TraceRejected, RejectionMessage));
        VeilTraceResult result = new(Schema.Version, "veil-trace-result", status,
            witness ? "veil-finite-causal-trace" : "not-established", output, path, pins[path],
            options.Timeout, model, manifestPath, tracePath, executionPath, trace.Events.Length,
            extracted.Graph.States.Count, indexed.Declarations.Select(d => d.Binding.Id).Order(StringComparer.Ordinal).ToList(),
            trace.Events.Select(e => bindings.Events.Single(b => b.Model == e.Model && b.Step == e.Step).Binding)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
            hiddenActions.Order(StringComparer.Ordinal).ToList(), pins, StageEvidence.Seal(output, pins), issues,
            Boundary) { Views = views };
        Files.WriteNew(Path.Combine(output, "result.json"), result);
        ProjectWorkflow.Render(result, options);
        return witness ? 0 : 1;
    }

    internal static List<Issue> Validate(VeilTraceResult result, string directory, bool current)
    {
        try
        {
            string Input(string name) => StageEvidence.Archived(directory, result.Fingerprints[name]);
            VeilTraceAnalysis config = ProjectInputs.Read<VeilTraceAnalysis>(Input(result.Config));
            CheckConfig(config);
            VeilNative native = ProjectInputs.Read<VeilNative>(Path.Combine(directory, "native.json"));
            VeilGraph graph = ProjectInputs.Read<VeilGraph>(Path.Combine(directory, "graph.json"));
            InstrumentManifest manifest = Instrumentation.ReadManifest(Input(result.Manifest));
            TraceEnvelope trace = TraceDocuments.Read(Input(result.Trace));
            ExecutionReceipt execution = ProjectInputs.Read<ExecutionReceipt>(Input(result.Execution));
            CorrespondenceConfiguration scope = ProjectInputs.Read<CorrespondenceConfiguration>(
                Input(ProjectInputs.Resolve(result.Config, config.Scope)));
            if (scope.SchemaVersion != Schema.Version || scope.Kind != "correspondence-scope" ||
                scope.AnnotationVersion != Markup.Version)
                throw Invalid("Archived Veil trace correspondence scope is invalid.");
            FormalTarget target = CorrespondenceInputs.Target(scope, config.Target, "veil");
            NativeLinkIndex links = VeilBackend.TraceIndex(Input(result.Model), native,
                new Dictionary<string, string>(FilePaths.Comparer) { [Input(result.Model)] = result.Fingerprints[result.Model] });
            HashSet<string> hidden = Hidden(target, native, links);
            Dictionary<string, VeilDeclaration> actions = native.Declarations.Where(d => d.Kind == "action")
                .ToDictionary(d => d.Name, StringComparer.Ordinal);
            var sources = config.Sources.Select(s => ProjectInputs.Resolve(result.Config, s)).ToList();
            if (sources.Any(s => Path.GetExtension(s) != ".cs") ||
                sources.Distinct(FilePaths.Comparer).Count() != sources.Count)
                throw Invalid("Archived Veil trace source list is invalid.");
            Dictionary<string, ArchivedSourceBinding> resolved = CorrespondenceEvidence.Bindings(sources,
                result.Bindings, result.Fingerprints, file => Files.Read(Input(file)), links.Declarations,
                hash => StageEvidence.Archived(directory, hash));
            string bridgePath = result.Fingerprints.Keys.Single(path => FilePaths.IsAbsolute(path) &&
                Path.GetFileName(path) == "VeilTraceBridge.lean");
            string toolDirectory = Path.GetDirectoryName(bridgePath)!;
            string Asset(string name) => Path.Combine(toolDirectory, name);
            string Artifact(string name) => result.Artifacts.ContainsKey(name)
                ? ProjectAcceptance.SafePath(directory, name)
                : throw Invalid("Missing archived Veil trace artifact: " + name);
            bool hasModules = scope.Synchronization?.Primitives.Count > 0 || target.Inputs.Count > 1;
            string scopePath = ProjectInputs.Resolve(result.Config, config.Scope);
            if (hasModules != result.Artifacts.ContainsKey("primitive-modules.txt") ||
                hasModules && !VeilPrimitiveKinds.ValidateArchive(scopePath, scope, target, native,
                    result.Fingerprints, Input, Artifact))
                throw Invalid("Archived Veil trace imports differ from their selected source closure.");
            List<string> modules = hasModules ? Files.Read(Artifact("primitive-modules.txt"))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() : [];
            string audit = hasModules ? Files.Read(Input(Asset("ModuleAuditBridge.lean")))
                .Replace("TLALINK_AUDIT_MODULES", JsonSerializer.Serialize(modules), StringComparison.Ordinal) : "";
            if (hasModules != result.Artifacts.ContainsKey("module-audit.json"))
                throw Invalid("Archived Veil trace module audit is missing or unexpected.");
            if (hasModules)
            {
                List<VeilModuleAudit> audited = ProjectInputs.Read<List<VeilModuleAudit>>(Artifact("module-audit.json"));
                if (!audited.Select(a => a.Module).SequenceEqual(modules) ||
                    audited.Any(a => a.Declarations.Any(d => d.Axioms.Any(ax =>
                        ax is not ("propext" or "Classical.choice" or "Quot.sound")))))
                    throw Invalid("Archived Veil trace module audit differs from selected imported declarations.");
            }
            string script = Asset("veil.sh");
            string driver = VeilBackend.TraceDriver(Files.Read(Input(result.Model)), config.Parameters,
                config.StateLimit, Projection(result.Views),
                name => Files.Read(Input(Asset(name))), audit);
            NativeProcessInvocation invocation = ProjectInputs.Read<NativeProcessInvocation>(
                Path.Combine(directory, "trace.invocation.json"));
            CheckArchivedViews(result, scope, links, manifest, Input, toolDirectory);
            RequireSnapshots(manifest, result.Views);
            CheckGraphViews(graph, result.Views);
            if (current)
            {
                Dictionary<string, string> tools = new(FilePaths.Comparer);
                VeilBackend.PinTools(tools, result.TimeoutSeconds);
                if (tools["tool:veil-linux"] != result.Fingerprints["tool:veil-linux"])
                    return [new(ErrorCode.WorkflowEvidenceStale, "Veil native installation changed.")];
            }
            bool witness = VeilTraceMatching.Match(graph, manifest, trace, actions, hidden, result.TimeoutSeconds);
            string status = witness ? "conforms" : "rejected";
            if (result.SchemaVersion != Schema.Version || result.Kind != "veil-trace-result" ||
                result.ConfigSha256 != result.Fingerprints[result.Config] ||
                config.SchemaVersion != Schema.Version || config.Kind != "veil-trace-analysis" ||
                config.StateLimit is < 1 or > 100000 ||
                graph.States.Count > config.StateLimit ||
                graph.Views?.Count != graph.States.Count ||
                graph.Views.Any(v => v.ValueKind != JsonValueKind.Object) ||
                native.Imports is not { Count: > 0 } || !native.Imports.Contains("Veil", StringComparer.Ordinal) ||
                native.Imports.Any(name => name is not ("Init" or "Veil") &&
                    !modules.Contains(name, StringComparer.Ordinal)) ||
                native.Declarations.Any(d => d.Kind is "trusted" or "assumption" or "state_constraint" or "other") ||
                native.Declarations.Count(d => d.Kind == "initializer") != 1 ||
                native.Module != config.Module || result.EventCount != trace.Events.Length ||
                result.StateCount != graph.States.Count || result.Status != status ||
                result.Claim != (witness ? "veil-finite-causal-trace" : "not-established") ||
                result.Boundary != Boundary ||
                manifest.Fingerprints.Any(p => result.Fingerprints.GetValueOrDefault(p.Key) != p.Value) ||
                result.Diagnostics.Count(d => d == new Issue(ErrorCode.TraceRejected, RejectionMessage)) != (witness ? 0 : 1) ||
                result.Diagnostics.Count(d => d.Is(ErrorCode.TraceRejected)) != (witness ? 0 : 1) ||
                result.Diagnostics.Any(d => d.Severity == "error" && !d.Is(ErrorCode.TraceRejected)) ||
                !result.Bindings.SequenceEqual(links.Declarations.Select(d => d.Binding.Id).Order(StringComparer.Ordinal)) ||
                result.Bindings.Any(id => !resolved.ContainsKey(id)) ||
                !result.ObservedBindings.SequenceEqual(trace.Events.Select(e =>
                    manifest.Events.Single(b => b.Model == e.Model && b.Step == e.Step).Binding)
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) ||
                manifest.Events.Any(e => e.Model != config.Target ||
                    !links.Declarations.Any(d => d.Binding.Id == e.Binding &&
                        d.Endpoint.Name == e.Operator && d.Arity == e.Arity &&
                        d.Captures?.Any(c => c.Point?.ToString().Equals(e.Point, StringComparison.OrdinalIgnoreCase) == true &&
                            c.Classification?.ToString().Equals(e.Classification, StringComparison.OrdinalIgnoreCase) == true &&
                            (c.Arguments?.Count ?? 0) == (e.ArgumentTypes?.Count ?? 0) &&
                            (c.Observe ?? []).SequenceEqual(e.Observations.Select(o => o.Id))) == true) ||
                    e.Observations.Any(o => !links.Declarations.Any(d =>
                        d.Binding.Id == o.Id && d.Endpoint.Kind == "state" && d.Endpoint.Name == o.Operator &&
                        d.Captures?.Any(c => c.Type?.ToString().Equals(o.Type, StringComparison.OrdinalIgnoreCase) == true) == true))) ||
                execution.ManifestSHA256 != result.Fingerprints[result.Manifest] ||
                execution.TraceSHA256 != result.Fingerprints[result.Trace] ||
                !FilePaths.Comparer.Equals(execution.TracePath, result.Trace) ||
                !execution.CompileInputs.All(p => result.Fingerprints.TryGetValue(p.Key, out string? hash) && hash == p.Value) ||
                !execution.References.All(p => result.Fingerprints.TryGetValue(p.Key, out string? hash) && hash == p.Value) ||
                !execution.BuildInputs.All(p => result.Fingerprints.TryGetValue(p.Key, out string? hash) && hash == p.Value) ||
                manifest.GeneratedFiles.Any(p => !execution.CompileInputs.TryGetValue(p.Key, out string? hash) ||
                    hash != p.Value || result.Fingerprints.GetValueOrDefault(p.Key) != hash) ||
                execution.BinarySHA256 != result.Fingerprints.GetValueOrDefault(execution.Binary) ||
                trace.Binaries.GetValueOrDefault(execution.Binary) != execution.BinarySHA256 ||
                invocation.TimeoutSeconds != result.TimeoutSeconds ||
                invocation.WorkingDirectory != result.Directory ||
                !invocation.Arguments.SequenceEqual(VeilBackend.TraceArguments()) ||
                !result.Fingerprints.ContainsKey(invocation.Executable) ||
                Files.Read(Path.Combine(directory, "Model.lean")) != driver ||
                Files.Hash(Path.Combine(directory, "veil.sh")) != result.Fingerprints[script] ||
                !result.Artifacts.ContainsKey("trace.log") ||
                !result.HiddenActions.SequenceEqual(hidden.Order(StringComparer.Ordinal)) ||
                !result.Fingerprints.ContainsKey(ProjectInputs.Resolve(result.Config, config.Scope)) ||
                !target.RequiredBindings!.Order(StringComparer.Ordinal).SequenceEqual(result.Bindings) ||
                !FilePaths.Comparer.Equals(ProjectInputs.Resolve(
                    ProjectInputs.Resolve(result.Config, config.Scope), target.Inputs[0]), result.Model))
                return [new(ErrorCode.WorkflowStageInconsistent, "Veil trace evidence contradicts the archived graph, trace or correspondence.")];
            return [];
        }
        catch (Exception error) when (error is InputException or JsonException or KeyNotFoundException or
            InvalidOperationException or ArgumentException or BadImageFormatException or IOException)
        {
            return [new(ErrorCode.WorkflowStageInconsistent, "Veil trace evidence is invalid: " + error.Message)];
        }
    }
}
