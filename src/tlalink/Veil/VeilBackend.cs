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
public sealed record VeilDeclaration(string Name, string Kind, int Start, int End);
public sealed record VeilProof(string Name, string Statement, List<string> Axioms);
public sealed record VeilNative(string Module, List<VeilDeclaration> Declarations, List<VeilProof> Proofs);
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
    private static List<string> Arguments(VeilAnalysis a) =>
        [.. Arguments(a.Mode), a.Temporal ? a.Properties.Single() : "", a.Execution];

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
        foreach (string path in new[] { Host, Asset("veil.sh"), Asset("VeilBridge.lean") })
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

    private static string Driver(string text, string bridge, VeilAnalysis? analysis)
    {
        // Lean's file map uses UTF-8 offsets after CRLF normalization.
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int end = text.TrimEnd().LastIndexOf('\n');
        if (end < 0 || !text[(end + 1)..].StartsWith("end ", StringComparison.Ordinal) ||
            !text.ReplaceLineEndings("\n").StartsWith("module\npublic import Veil\n", StringComparison.Ordinal))
            throw Invalid("Use one self-contained Veil module with the documented header and final end line.");
        return text[..(end + 1)] + (analysis == null ? "\n" : "\n" + VeilChecks.Command(analysis) + "\n") + bridge + "\n" + text[(end + 1)..];
    }

    private static VeilNative Execute(string model, string work, int timeout, Dictionary<string, string> pins, VeilAnalysis? analysis)
    {
        Directory.CreateDirectory(work);
        string text = Files.ReadPinned(model, pins);
        File.Copy(Asset("veil.sh"), Path.Combine(work, "veil.sh"));
        File.WriteAllText(Path.Combine(work, "Model.lean"), Driver(text, Files.ReadPinned(Asset("VeilBridge.lean"), pins), analysis));
        string mode = analysis?.Mode ?? "index";
        var run = ProjectWorkflow.Invoke(Host, analysis == null ? Arguments(mode) : Arguments(analysis), work, timeout, mode, allowFailure: true);
        string output = Path.Combine(work, "native.json");
        if (run.ExitCode != 0 || !File.Exists(output))
        {
            string log = Path.Combine(work, mode + ".log");
            string? detail = File.ReadLines(log).FirstOrDefault(line =>
                line.Contains(": error", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal));
            throw new InputException(ErrorCode.WorkflowStageFailed,
                $"Veil {mode} incomplete{(detail == null ? "" : ": " + detail.Trim())}; see {log}");
        }
        return ProjectInputs.Read<VeilNative>(output);
    }

    internal static NativeLinkIndex Index(string model, string work, int timeout, Dictionary<string, string> pins) =>
        Attach(model, Files.ReadPinned(model, pins), Execute(model, work, timeout, pins, null));

    private static NativeLinkIndex Attach(string model, string text, VeilNative native)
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
            spans.Add(new(new(d.Name, native.Module, d.Kind, Files.At(model, text, start, end), text[start..end]), start, end));
        }
        var links = FormalCorrespondence.Attach(model, text, spans, Links.Comments(text, "veil"));
        if (links.Any(l => l.Captures is { Count: > 0 } || l.Binding.Source == null))
            throw Invalid("Veil requires model-owned C# selectors without captures.");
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
        if (native.Module != a.Module || declarations.Count(d => d.Kind == "initializer") != 1 ||
            !declarations.Any(d => d.Kind == "action") || declarations.Any(d => d.Kind is "trusted" or "other") ||
            a.Mode == "model-check" && declarations.Count(d => d.Kind == "termination") != 1 ||
            (a.Temporal ? declarations.Count(d => d.Kind == "temporal" && d.Name == a.Properties.Single()) != 1 :
                !declarations.Where(d => d.Kind == "safety").Select(d => d.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(a.Properties.Order(StringComparer.Ordinal))))
            throw Invalid("Veil module, safety selection or unsupported trusted/unchecked clause.");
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
        string model = target.Inputs.Single();
        Program.PinTool(pins);
        PinTools(pins, options.Timeout);
        VeilNative native = Execute(model, work, options.Timeout, pins, a);
        Audit(a, native);
        VeilSearch? search = VeilChecks.Read(a, Path.Combine(work, "search.json"));
        var index = Attach(model, Files.ReadPinned(model, pins), native);
        var source = CSharpScope.Parse(a.Sources, options.Many("reference"), options.Has("define") ? options.Many("define") : null,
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
        FormalTarget target = CorrespondenceInputs.Target(ProjectInputs.Read<CorrespondenceConfiguration>(Input(scope)), a.Target, "veil");
        VeilNative native = ProjectInputs.Read<VeilNative>(Artifact("native.json"));
        Audit(a, native);
        string text = Files.Read(Input(r.Model));
        var links = Attach(r.Model, text, native);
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
            !FilePaths.Comparer.Equals(ProjectInputs.Resolve(scope, target.Inputs.Single()), r.Model) ||
            !r.Properties.SequenceEqual(a.Properties) || !r.Bindings.SequenceEqual(target.RequiredBindings!.Order(StringComparer.Ordinal)) ||
            !r.Bindings.SequenceEqual(links.Declarations.Select(l => l.Binding.Id).Order(StringComparer.Ordinal)) ||
            JsonSerializer.Serialize(r.Proofs) != JsonSerializer.Serialize(native.Proofs) ||
            invocation.TimeoutSeconds != r.TimeoutSeconds || invocation.WorkingDirectory != r.Directory ||
            !invocation.Arguments.SequenceEqual(Arguments(a)) || !r.Fingerprints.ContainsKey(invocation.Executable) ||
            Files.Read(Artifact("Model.lean")) != Driver(text, Files.Read(Input(Asset("VeilBridge.lean"))), a) ||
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
