using System.Text;
using System.Text.Json;

namespace TlaLink;

public sealed record VeilAnalysis(int SchemaVersion, string Kind, string Scope, string Target,
    List<string> Sources, string Module, List<string> Properties, string Mode = "inductive",
    Dictionary<string,string>? Parameters = null, string? Fairness = null, string Execution = "interpreted")
{
    internal string Stage => "veil-" + Mode;
    internal bool Temporal => Mode is "temporal-check" or "temporal-proof";
    internal bool Search => Mode is "model-check" or "temporal-check";
}
public sealed record VeilDeclaration(string Name, string Kind, int Start, int End, List<string>? Parameters = null);
public sealed record VeilProof(string Name, string Statement, List<string> Axioms);
public sealed record VeilNative(string Module, List<VeilDeclaration> Declarations, List<VeilProof> Proofs,
    List<string>? Imports = null);
public sealed record VeilResult(int SchemaVersion, string Kind, string Status, string Claim, string Directory,
    string Config, string ConfigSha256, int TimeoutSeconds, string Model, List<string> Properties,
    List<string> Bindings, List<VeilProof> Proofs, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary, string Stage,
    VeilSearch? Search, string? Fairness, List<VeilTraceStep> Steps,
    List<string> UnlinkedActions) : IAnalysisResult, IArtifactEvidence;

internal static class VeilBackend
{
    private const string Tool = "tool:veil-linux";
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, name);
    private static InputException Invalid(string text) => new(ErrorCode.InvalidWorkflowInput, text);
    private static string Host => ProjectWorkflow.Executable(OperatingSystem.IsWindows() ? "wsl" : "bash");
    private static List<string> Arguments(string mode) => OperatingSystem.IsWindows()
        ? ["-d", "Ubuntu", "--exec", "bash", "veil.sh", mode] : ["veil.sh", mode];
    internal static List<string> TraceArguments() => Arguments("trace");
    private static List<string> Arguments(VeilAnalysis a) =>
        [.. Arguments(a.Mode), a.Temporal ? a.Properties.Single() : "", a.Execution];

    private static string AuditBridge(List<string> modules, Dictionary<string, string> pins)
    {
        if (modules.Count == 0) return "";
        string path = Asset("ModuleAuditBridge.lean");
        Files.Pin(pins, path, Files.Hash(path));
        return Files.ReadPinned(path, pins).Replace("TLALINK_AUDIT_MODULES",
            JsonSerializer.Serialize(modules), StringComparison.Ordinal);
    }

    internal static VeilAnalysis Load(string config, Dictionary<string, string> pins)
    {
        VeilAnalysis a = JsonSerializer.Deserialize<VeilAnalysis>(Files.ReadPinned(config, pins), ProjectInputs.Json)
            ?? throw Invalid("Missing Veil configuration.");
        if (a.SchemaVersion != Schema.Version || a.Kind != "veil-analysis" || string.IsNullOrWhiteSpace(a.Module)
            || a.Properties.Count == 0 || a.Properties.Any(string.IsNullOrWhiteSpace) ||
            a.Properties.Distinct().Count() != a.Properties.Count || a.Sources.Count == 0)
            throw Invalid("Expected veil-analysis with one module, named safety properties and explicit C# sources.");
        VeilChecks.Validate(a);
        string scope = ProjectInputs.Resolve(config, a.Scope);
        _ = CorrespondenceInputs.Target(CorrespondenceInputs.Load(scope, pins), a.Target, "veil");
        List<string> sources = a.Sources.Select(s => ProjectInputs.Resolve(config, s)).ToList();
        if (sources.Distinct(FilePaths.Comparer).Count() != sources.Count || sources.Any(s => Path.GetExtension(s) != ".cs"))
            throw Invalid("Veil requires distinct C# files.");
        foreach (string s in sources) Files.Pin(pins, s, Files.Hash(s));
        return a with { Scope = scope, Sources = sources };
    }

    internal static void PinTools(Dictionary<string, string> pins, int timeout)
    {
        foreach (string path in new[] { Host, Asset("veil.sh"), Asset("VeilBridge.lean"), Asset("VeilTraceBridge.lean") })
            Files.Pin(pins, path, Files.Hash(path));
        string work = Directory.CreateTempSubdirectory("tlalink-veil-").FullName;
        try
        {
            File.Copy(Asset("veil.sh"), Path.Combine(work, "veil.sh"));
            var run = ProjectWorkflow.Invoke(Host, Arguments("fingerprint"), work, timeout, "tools", allowFailure: true);
            string digest = run.Text.Trim();
            if (run.ExitCode != 0 || digest.Length != 64 || !digest.All(char.IsAsciiHexDigit))
                throw new InputException(ErrorCode.WorkflowPrerequisiteMissing,
                    "Missing or incompatible Lean/Veil installation. Run scripts/Initialize-Veil.sh in Ubuntu first.");
            Files.Pin(pins, Tool, digest);
        }
        finally
        {
            // WSL can briefly retain its Windows working-directory handle after exit.
            for (int retry = 0; ; retry++)
            {
                try { Directory.Delete(work, true); break; }
                catch (IOException) when (OperatingSystem.IsWindows() && retry < 10) { Thread.Sleep(100); }
            }
        }
    }

    private static string Driver(string text, string bridge, VeilAnalysis? analysis, string audit = "")
    {
        // Lean's file map uses UTF-8 offsets after CRLF normalization.
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int end = text.TrimEnd().LastIndexOf('\n');
        if (end < 0 || !text[(end + 1)..].StartsWith("end ", StringComparison.Ordinal) ||
            !text.ReplaceLineEndings("\n").StartsWith("module\npublic import Veil\n", StringComparison.Ordinal))
            throw Invalid("Use one Veil module with the documented header and final end line.");
        return text[..(end + 1)] + (audit.Length == 0 ? "" : "\n" + audit + "\n") +
            (analysis == null ? "\n" : "\n" + VeilChecks.Command(analysis) + "\n") +
            bridge + "\n" + text[(end + 1)..];
    }

    private static VeilNative Execute(string model, string work, int timeout, Dictionary<string, string> pins, VeilAnalysis? analysis)
    {
        Directory.CreateDirectory(work);
        string text = Files.ReadPinned(model, pins);
        string imports = Path.Combine(work, "primitive-modules.txt");
        List<string> modules = File.Exists(imports) ?
            Files.Read(imports).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() : [];
        File.Copy(Asset("veil.sh"), Path.Combine(work, "veil.sh"));
        File.WriteAllText(Path.Combine(work, "Model.lean"),
            Driver(text, Files.ReadPinned(Asset("VeilBridge.lean"), pins), analysis, AuditBridge(modules, pins)));
        string mode = analysis?.Mode ?? "index";
        var run = ProjectWorkflow.Invoke(Host, analysis == null ? Arguments(mode) : Arguments(analysis), work, timeout, mode, allowFailure: true);
        string output = Path.Combine(work, "native.json");
        if (run.ExitCode != 0 || !File.Exists(output))
        {
            string log = Path.Combine(work, mode + ".log");
            List<string> lines = File.ReadLines(log).ToList();
            string? detail = lines.FirstOrDefault(line =>
                line.Contains(": error", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal));
            detail = FailureDetail(mode, lines, detail);
            throw new InputException(ErrorCode.WorkflowStageFailed,
                $"Veil {mode} incomplete{(detail == null ? "" : ": " + detail.Trim())}; see {log}");
        }
        return ProjectInputs.Read<VeilNative>(output);
    }

    internal static string? FailureDetail(string mode, IReadOnlyList<string> lines, string? detail)
    {
        if (mode != "inductive") return detail;
        string? generation = lines.FirstOrDefault(line =>
            line.Contains("Failed to build counterexample", StringComparison.Ordinal));
        if (generation != null)
            return "Native Veil theorem generation failed before preservation obligations were emitted; " +
                "a later missing-theorem diagnostic is secondary. Native detail: " + generation.Trim();
        if (detail?.Contains("lean.unknownIdentifier", StringComparison.Ordinal) == true &&
            detail.Contains("Unknown constant", StringComparison.Ordinal))
            return "Veil did not generate a selected action/property preservation obligation. " +
                "The property is not inductive for that action as authored; strengthen a valid support invariant " +
                "or correct the transition. Native detail: " + detail.Trim();
        return detail;
    }

    internal static NativeLinkIndex Index(string model, string work, int timeout, Dictionary<string, string> pins,
        ImplementationLanguage implementationLanguage = ImplementationLanguage.CSharp) =>
        Attach(model, Files.ReadPinned(model, pins), Execute(model, work, timeout, pins, null), implementationLanguage);

    internal static NativeLinkIndex TraceIndex(string model, VeilNative native, Dictionary<string, string> pins,
        ImplementationLanguage implementationLanguage = ImplementationLanguage.CSharp) =>
        Attach(model, Files.ReadPinned(model, pins), native, implementationLanguage);

    internal static (VeilNative Native, VeilGraph Graph) ExportGraph(string model, string work, int timeout,
        Dictionary<string, string> pins, Dictionary<string, string>? parameters, int stateLimit,
        string projection = "Lean.Json.mkObj []", string? primitiveScope = null)
    {
        if (stateLimit is < 1 or > 100000)
            throw Invalid("Veil trace state limit must be between 1 and 100000.");
        Directory.CreateDirectory(work);
        List<string> modules = [];
        if (primitiveScope != null)
        {
            CorrespondenceConfiguration scope = CorrespondenceInputs.Load(primitiveScope, pins);
            List<string> ids = (scope.Synchronization?.Primitives ?? []).Select(p =>
                Primitives.Load(FilePaths.Full(p, Path.GetDirectoryName(primitiveScope)!), pins).Id).ToList();
            FormalTarget target = scope.Targets.SingleOrDefault(t => t.Language == "veil" &&
                FilePaths.Comparer.Equals(t.Inputs[0], model)) ??
                throw Invalid("Veil trace model is not the root of its selected scope.");
            modules = VeilPrimitiveKinds.Prepare(primitiveScope, ids, work, pins, target.Inputs.Skip(1));
            if (modules.Count > 0)
            {
                List<SelectedPrimitive> kinds = ids.Count == 0 ? [] : Primitives.SelectVeilScope(primitiveScope, ids);
                Files.WriteNew(Path.Combine(work, "kind-indexes.json"), kinds.Select(item =>
                    VeilPrimitiveKinds.Index(item.Module, VeilPrimitiveKinds.Operators(item.Primitive),
                        timeout, pins, VeilPrimitiveKinds.Dependencies(item, kinds))).ToList());
            }
        }
        string text = Files.ReadPinned(model, pins);
        File.Copy(Asset("veil.sh"), Path.Combine(work, "veil.sh"));
        File.WriteAllText(Path.Combine(work, "Model.lean"), TraceDriver(text, parameters, stateLimit,
            projection,
            name => Files.ReadPinned(Asset(name), pins), AuditBridge(modules, pins)));
        var run = ProjectWorkflow.Invoke(Host, Arguments("trace"), work, timeout, "trace", allowFailure: true);
        if (run.ExitCode != 0 || !File.Exists(Path.Combine(work, "native.json")) ||
            !File.Exists(Path.Combine(work, "graph.json")))
            throw new InputException(ErrorCode.WorkflowStageFailed, "Veil trace graph extraction incomplete; see " +
                Path.Combine(work, "trace.log"));
        VeilNative native = ProjectInputs.Read<VeilNative>(Path.Combine(work, "native.json"));
        if (native.Imports is not { Count: > 0 } || !native.Imports.Contains("Veil", StringComparer.Ordinal) ||
            modules.Any(name => !native.Imports.Contains(name, StringComparer.Ordinal)) ||
            native.Imports.Any(name => name is not ("Init" or "Veil") && !modules.Contains(name, StringComparer.Ordinal)))
            throw Invalid("Veil trace imports must match the selected primitive modules.");
        return (native, ProjectInputs.Read<VeilGraph>(Path.Combine(work, "graph.json")));
    }

    internal static string TraceDriver(string text, Dictionary<string, string>? parameters, int stateLimit,
        string projection, Func<string, string> asset, string audit = "")
    {
        string instantiation = string.Join(", ", (parameters ?? []).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + " := " + p.Value));
        string graph = asset("VeilTraceBridge.lean")
            .Replace("TLALINK_PARAMETERS", instantiation, StringComparison.Ordinal)
            .Replace("TLALINK_STATE_LIMIT", stateLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StringComparison.Ordinal)
            .Replace("TLALINK_VIEWS", projection, StringComparison.Ordinal);
        return Driver(text, asset("VeilBridge.lean") + "\n" + graph, null, audit);
    }

    private static NativeLinkIndex Attach(string model, string text, VeilNative native,
        ImplementationLanguage implementationLanguage = ImplementationLanguage.CSharp)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal));
        UTF8Encoding utf8 = new(false, true);
        int Original(int offset)
        {
            int end = utf8.GetCharCount(bytes, 0, offset);
            for (int i = 0; i < end; i++)
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') end++;
            return end;
        }
        List<NativeDeclarationSpan> spans = [];
        foreach (var d in native.Declarations)
        {
            if (d.Start < 0 || d.End <= d.Start || d.End > bytes.Length) throw Invalid("Invalid Veil declaration range.");
            int start = Original(d.Start), end = Original(d.End);
            spans.Add(new(new(d.Name, native.Module, d.Kind, Files.At(model, text, start, end), text[start..end]),
                start, end, d.Kind == "action" ? d.Parameters?.Count ?? 0 : 0));
        }
        var comments = Links.Comments(text, "veil");
        _ = VeilPrimitiveInstances.Parse(model, text, spans);
        var links = FormalCorrespondence.Attach(model, text, spans, comments, instances: true,
            implementationLanguage: implementationLanguage);
        if (implementationLanguage == ImplementationLanguage.CSharp && links.Any(l => l.Binding.Source == null))
            throw Invalid("Veil requires model-owned C# selectors.");
        return new(spans, links, []);
    }

    private static List<string> UnlinkedActions(VeilNative native, NativeLinkIndex links) =>
        native.Declarations.Where(d => d.Kind == "action").Select(d => d.Name)
            .Except(links.Declarations.Select(d => d.Endpoint.Name), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();

    internal static void Audit(VeilAnalysis a, VeilNative native)
    {
        var declarations = native.Declarations;
        VeilChecks.Validate(a);
        if (native.Module != a.Module)
            throw Invalid($"Veil module is '{native.Module}', but the config selects '{a.Module}'.");
        if (declarations.Count(d => d.Kind == "initializer") != 1)
            throw Invalid("Veil analysis requires exactly one generated initializer.");
        if (!declarations.Any(d => d.Kind == "action"))
            throw Invalid("Veil analysis requires at least one action.");
        List<string> unsupported = declarations.Where(d => d.Kind is "trusted" or "other" or "assumption" or "state_constraint")
            .Select(d => $"{d.Kind}:{d.Name}").ToList();
        if (unsupported.Count > 0)
            throw Invalid("Veil analysis rejects trusted, unchecked, assumption or state-constraint declarations: " +
                string.Join(", ", unsupported));
        if (a.Mode == "model-check" && declarations.Count(d => d.Kind == "termination") != 1)
            throw Invalid("Veil model-check requires exactly one explicit termination clause; use 'termination false' when every stuck state is a deadlock.");
        if (a.Temporal)
        {
            if (declarations.Count(d => d.Kind == "temporal" && d.Name == a.Properties.Single()) != 1)
                throw Invalid("Veil temporal config must select exactly one declared temporal property.");
        }
        else
        {
            List<string> declared = declarations.Where(d => d.Kind == "safety").Select(d => d.Name)
                .Order(StringComparer.Ordinal).ToList();
            if (!declared.SequenceEqual(a.Properties.Order(StringComparer.Ordinal)))
                throw Invalid("Veil safety selection must exactly match declared safety properties. Declared: " +
                    string.Join(", ", declared) + "; selected: " + string.Join(", ", a.Properties.Order(StringComparer.Ordinal)));
        }
        if (a.Search)
        {
            if (native.Proofs.Count != 0) throw Invalid("Unexpected proofs on a finite search.");
            return;
        }
        var goals = declarations.Where(d => d.Kind is "safety" or "invariant").Select(d => d.Name).Append("doesNotThrow");
        var expected = declarations.Where(d => d.Kind is "initializer" or "action")
            .SelectMany(d => goals.Select(g => $"{a.Module}.{d.Name}_{g}")).ToList();
        if (a.Temporal) expected.Add($"{a.Module}.{a.Properties.Single()}._proof");
        if (expected.Distinct().Count() != expected.Count ||
            !expected.Order(StringComparer.Ordinal).SequenceEqual(native.Proofs.Select(p => p.Name).Order(StringComparer.Ordinal)) ||
            native.Proofs.Any(p => string.IsNullOrWhiteSpace(p.Statement) ||
                p.Axioms.Any(ax => ax is not ("propext" or "Classical.choice" or "Quot.sound"))))
            throw Invalid("Missing, duplicate or untrusted Veil proof obligation.");
    }

    internal static int Run(CliOptions options)
    {
        if (options.Command == "read-veil") return StageEvidence.Read<VeilResult>(options, "veil-result", Validate);
        string config = FilePaths.Full(options.Required("config")), work = FilePaths.Full(options.Required("output"));
        if (Directory.Exists(work) || File.Exists(work)) throw Invalid("Veil output must be new.");
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        VeilAnalysis a = Load(config, pins);
        var scope = CorrespondenceInputs.Load(a.Scope, pins);
        FormalTarget target = CorrespondenceInputs.Target(scope, a.Target, "veil");
        string model = target.Inputs[0];
        Program.PinTool(pins);
        PinTools(pins, options.Timeout);
        List<string> primitiveIds = (scope.Synchronization?.Primitives ?? [])
            .Select(p => Primitives.Load(FilePaths.Full(p, Path.GetDirectoryName(a.Scope)!), pins).Id).ToList();
        List<SelectedPrimitive> selectedKinds = primitiveIds.Count == 0 ? [] :
            Primitives.SelectVeilScope(a.Scope, primitiveIds);
        List<string> primitiveModules = VeilPrimitiveKinds.Prepare(a.Scope, primitiveIds, work, pins, target.Inputs.Skip(1));
        if (primitiveModules.Count > 0)
        {
            List<VeilKindIndex> kinds = selectedKinds.Select(item => VeilPrimitiveKinds.Index(item.Module,
                VeilPrimitiveKinds.Operators(item.Primitive), options.Timeout, pins,
                VeilPrimitiveKinds.Dependencies(item, selectedKinds))).ToList();
            Files.WriteNew(Path.Combine(work, "kind-indexes.json"), kinds);
        }
        VeilNative native = Execute(model, work, options.Timeout, pins, a);
        if (native.Imports is not { Count: > 0 } ||
            primitiveModules.Any(m => !native.Imports.Contains(m, StringComparer.Ordinal)) ||
            native.Imports.Any(m => m is not ("Init" or "Veil") && !primitiveModules.Contains(m, StringComparer.Ordinal)))
            throw Invalid("Veil model imports must be exactly its selected primitive kinds and Veil.");
        Audit(a, native);
        VeilSearch? search = VeilChecks.Read(a, Path.Combine(work, "search.json"));
        var index = Attach(model, Files.ReadPinned(model, pins), native);
        if (VeilPrimitiveInstances.Parse(model, Files.ReadPinned(model, pins), index.Spans)
            .Any(i => !selectedKinds.Any(k => Path.GetFileNameWithoutExtension(k.Module) ==
                i.Instance.KindInstance)))
            throw Invalid("A Veil instance must select a declared primitive kind module.");
        var source = CSharpScope.Parse(a.Sources, options.Many("reference"), options.Has("define") ? options.Many("define") : null,
            includeFrameworkReferences: CSharpLanguages.IncludeFrameworkReferences(options),
            languageVersion: options.Get("language-version", CSharpLanguages.Default));
        source.RequireCompilable();
        List<Issue> issues = [];
        var bindings = index.Declarations.Select(d => d.Binding.Id).Order(StringComparer.Ordinal).ToList();
        if (!bindings.SequenceEqual(target.RequiredBindings!.Order(StringComparer.Ordinal)))
            throw Invalid("Veil model bindings must match the selected scope exactly.");
        FormalCorrespondence.Match(source, index.Declarations, a.Target, bindings, issues);
        source.ApplyCorrespondence(scope);
        issues.AddRange(source.Diagnostics);
        foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        PinTools(pins, options.Timeout);
        string status = issues.Any(i => i.Severity == "error") ? "incomplete" : search?.Violation != null ? "rejected" : "passed";
        if (VeilChecks.Diagnostic(search) is { } diagnostic) issues.Add(diagnostic);
        VeilResult result = new(Schema.Version, "veil-result", status, status == "passed" ? VeilChecks.Claim(a.Stage) : "not-established",
            work, config, pins[config], options.Timeout, model, a.Properties, bindings, native.Proofs, pins,
            StageEvidence.Seal(work, pins), issues, VeilChecks.Boundary(a.Stage), a.Stage, search, a.Fairness,
            search?.TraceStates > 0 ? VeilChecks.Steps(Path.Combine(work, "search.json"), index.Declarations) : [],
            UnlinkedActions(native, index));
        Files.WriteNew(Path.Combine(work, "result.json"), result);
        ProjectWorkflow.Render(result, options);
        return status == "passed" ? 0 : status == "rejected" ? 1 : 2;
    }

    internal static List<Issue> Validate(VeilResult r, string directory, bool current)
    {
        string Input(string file) => r.Fingerprints.TryGetValue(file, out string? hash)
            ? StageEvidence.Archived(directory, hash) : throw Invalid("Missing Veil input: " + file);
        string Artifact(string name) => r.Artifacts.ContainsKey(name) ? ProjectAcceptance.SafePath(directory, name)
            : throw Invalid("Missing Veil artifact: " + name);
        VeilAnalysis a = ProjectInputs.Read<VeilAnalysis>(Input(r.Config));
        string scope = ProjectInputs.Resolve(r.Config, a.Scope);
        CorrespondenceConfiguration scopeDocument = ProjectInputs.Read<CorrespondenceConfiguration>(Input(scope));
        FormalTarget target = CorrespondenceInputs.Target(scopeDocument, a.Target, "veil");
        VeilNative native = ProjectInputs.Read<VeilNative>(Artifact("native.json"));
        Audit(a, native);
        string text = Files.Read(Input(r.Model));
        var links = Attach(r.Model, text, native);
        bool hasModules = scopeDocument.Synchronization?.Primitives.Count > 0 || target.Inputs.Count > 1;
        if (hasModules != r.Artifacts.ContainsKey("primitive-modules.txt") ||
            hasModules && !VeilPrimitiveKinds.ValidateArchive(scope, scopeDocument, target, native, r.Fingerprints, Input, Artifact))
            return [new(ErrorCode.WorkflowStageInconsistent, "Archived Veil primitive imports differ from the selected scope.")];
        List<string> modules = hasModules ? Files.Read(Artifact("primitive-modules.txt"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() : [];
        string audit = hasModules ? Files.Read(Input(Asset("ModuleAuditBridge.lean")))
            .Replace("TLALINK_AUDIT_MODULES", JsonSerializer.Serialize(modules), StringComparison.Ordinal) : "";
        if (hasModules != r.Artifacts.ContainsKey("module-audit.json"))
            return [new(ErrorCode.WorkflowStageInconsistent, "Archived Veil import audit is missing or unexpected.")];
        if (hasModules)
        {
            List<VeilModuleAudit> audited = ProjectInputs.Read<List<VeilModuleAudit>>(Artifact("module-audit.json"));
            if (!audited.Select(a => a.Module).SequenceEqual(modules) ||
                audited.Any(a => a.Declarations.Any(d => d.Axioms.Any(ax =>
                    ax is not ("propext" or "Classical.choice" or "Quot.sound")))))
                return [new(ErrorCode.WorkflowStageInconsistent, "Archived Veil import audit differs from selected modules.")];
        }
        if (native.Imports is not { Count: > 0 } || native.Imports.Any(m => m is not ("Init" or "Veil") &&
            !modules.Contains(m, StringComparer.Ordinal)) ||
            VeilPrimitiveInstances.Parse(r.Model, text, links.Spans)
                .Any(i => !modules.Contains(i.Instance.KindInstance, StringComparer.Ordinal)))
            return [new(ErrorCode.WorkflowStageInconsistent, "Archived Veil native imports or instances are not declared.")];
        var resolved = CorrespondenceEvidence.Bindings(a.Sources.Select(s => ProjectInputs.Resolve(r.Config, s)),
            r.Bindings, r.Fingerprints, file => Files.Read(Input(file)), links.Declarations,
            hash => StageEvidence.Archived(directory, hash));
        var invocation = ProjectInputs.Read<NativeProcessInvocation>(Artifact(a.Mode + ".invocation.json"));
        _ = Artifact(a.Mode + ".log");
        VeilSearch? search = a.Search ? VeilChecks.Read(a, Artifact("search.json")) : null;
        List<VeilTraceStep> steps = search?.TraceStates > 0 ? VeilChecks.Steps(Artifact("search.json"), links.Declarations) : [];
        Issue? diagnostic = VeilChecks.Diagnostic(search);
        string status = r.Diagnostics.Any(i => i.Severity == "error" && i != diagnostic) ? "incomplete" :
            diagnostic == null ? "passed" : "rejected";
        if (r.Bindings.Count == 0 || r.Bindings.Any(id => !resolved.ContainsKey(id) || Markup.Name(id).Alias != a.Target) ||
            r.ConfigSha256 != r.Fingerprints[r.Config] || a.Kind != "veil-analysis" || a.SchemaVersion != Schema.Version ||
            !r.Fingerprints.ContainsKey(Tool) || a.Sources.Count == 0 || a.Sources.Any(s => !r.Fingerprints.ContainsKey(ProjectInputs.Resolve(r.Config, s))) ||
            !FilePaths.Comparer.Equals(ProjectInputs.Resolve(scope, target.Inputs[0]), r.Model) ||
            !r.Properties.SequenceEqual(a.Properties) || !r.Bindings.SequenceEqual(target.RequiredBindings!.Order(StringComparer.Ordinal)) ||
            !r.Bindings.SequenceEqual(links.Declarations.Select(l => l.Binding.Id).Order(StringComparer.Ordinal)) ||
            JsonSerializer.Serialize(r.Proofs) != JsonSerializer.Serialize(native.Proofs) ||
            invocation.TimeoutSeconds != r.TimeoutSeconds || invocation.WorkingDirectory != r.Directory ||
            !invocation.Arguments.SequenceEqual(Arguments(a)) || !r.Fingerprints.ContainsKey(invocation.Executable) ||
            Files.Read(Artifact("Model.lean")) != Driver(text, Files.Read(Input(Asset("VeilBridge.lean"))), a, audit) ||
            Files.Hash(Artifact("veil.sh")) != r.Fingerprints[Asset("veil.sh")] ||
            r.Stage != a.Stage || r.Fairness != a.Fairness || r.Search != search ||
            !r.UnlinkedActions.SequenceEqual(UnlinkedActions(native, links)) ||
            !r.Steps.SequenceEqual(steps, VeilStepComparer.Instance) ||
            diagnostic != null && r.Diagnostics.Count(d => d == diagnostic) != 1 ||
            r.Status != status || r.Claim != (status == "passed" ? VeilChecks.Claim(a.Stage) : "not-established") ||
            r.Boundary != VeilChecks.Boundary(a.Stage))
            return [new(ErrorCode.WorkflowStageInconsistent, "Veil evidence differs from the archived module, obligations or invocation.")];
        if (current)
        {
            Dictionary<string, string> pins = new(FilePaths.Comparer);
            PinTools(pins, r.TimeoutSeconds);
            if (pins[Tool] != r.Fingerprints[Tool]) return [new(ErrorCode.WorkflowEvidenceStale, "Veil installation changed.")];
        }
        return [];
    }

    private sealed class VeilStepComparer : IEqualityComparer<VeilTraceStep>
    {
        public static readonly VeilStepComparer Instance = new();
        public bool Equals(VeilTraceStep? x, VeilTraceStep? y) => x != null && y != null &&
            x.Index == y.Index && x.Action == y.Action && x.Bindings.SequenceEqual(y.Bindings) &&
            x.Arguments.Count == y.Arguments.Count && x.Arguments.Zip(y.Arguments).All(pair =>
                pair.First.Name == pair.Second.Name && JsonElement.DeepEquals(pair.First.Value, pair.Second.Value));
        public int GetHashCode(VeilTraceStep obj) => obj.Index;
    }
}
