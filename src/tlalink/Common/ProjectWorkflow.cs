using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace TlaLink;

public static partial class ProjectWorkflow
{
    /// <summary>Longest stage or profile timeout a project may declare (48 hours).</summary>
    public const int MaxStageTimeoutSeconds = 172800;

    internal static IReadOnlyList<string>? CliHost { get; set; }

    public static int Run(CliOptions options)
    {
        string path = FilePaths.Full(options.Required("project"));
        if (options.Command == "expand")
        {
            ProjectExpansion expansion = ProjectComposition.Expand(path);
            if (options.Optional("output") is string destination) Files.WriteNew(FilePaths.Full(destination), expansion);
            Render(expansion, options);
            return 0;
        }
        var (project, policy) = ProjectInputs.Load(path);
        if (options.Command == "record-review") return ProjectAcceptance.RecordReview(path, project, policy, options);
        if (options.Command == "accept") return ProjectAcceptance.Run(path, project, policy, options);
        if (options.Command == "check-stage") return CheckStage(path, project, policy, options);
        List<AnalysisScenario> scenarios = options.Optional("scenario") is string selected
            ? [project.Scenarios.SingleOrDefault(s => s.Id == selected)
                ?? throw new InputException(ErrorCode.InvalidWorkflowInput, "Unknown scenario: " + selected)]
            : project.Scenarios;
        Dictionary<string, TlaDocument> parsed = new(FilePaths.Comparer);
        List<PrimitiveResolution> primitives = [];
        List<PlannedRegion> regions = [];
        List<StageAssumptions> assumptions = [];
        List<Issue> assumptionIssues = [];
        Dictionary<string, string> pins = Pins(path, project, policy, scenarios, parsed, primitives, regions, assumptions, assumptionIssues);
        List<CheckCoverage> coverage = ProjectInputs.Coverage(project, policy, scenarios.Select(s => s.Id));
        List<Issue> coverageIssues = coverage.SelectMany(o => o.Gaps.Select(gap =>
            new Issue(ErrorCode.WorkflowPrerequisiteMissing, o.Id + ": " + gap))).ToList();
        List<Issue> primitiveReviewIssues = primitives
            .SelectMany(primitive => primitive.Primitive.Verification.Scenarios.SelectMany(scenario =>
                policy.Requirements.Where(requirement => requirement.Scenario == scenario &&
                    requirement.Reviews?.Contains(primitive.Primitive.Verification.Inspection, StringComparer.Ordinal) == true)
                .Select(requirement => new Issue(ErrorCode.InvalidWorkflowInput,
                    "Primitive " + primitive.Primitive.Id + " verification scenario " + scenario +
                    " cannot require its own inspection " + primitive.Primitive.Verification.Inspection +
                    " (requirement " + requirement.Id + "); use a separate scenario-correspondence obligation so verification can be accepted before primitive inspection."))))
            .DistinctBy(issue => issue.Message, StringComparer.Ordinal)
            .ToList();
        List<Issue> blocking = [.. SynchronizationWorkflow.Blocking(regions, primitives), .. assumptionIssues, .. primitiveReviewIssues];
        if (options.Command == "doctor")
        {
            ProjectPlan report = new(
                Schema.Version, "project-preflight",
                project.Id, blocking.Count > 0 ? "failed" : coverageIssues.Count == 0 ? "ready" : "incomplete", project.Compiler,
                project.AnnotationVersion,
                primitives.Select(p => new PlannedPrimitive(p.Scope, p.Manifest, p.Primitive, p.Module,
                    ProjectAcceptance.ReviewStatus(path, project, p.Primitive.Verification.Inspection),
                    project.Obligations.Single(o => o.Id == p.Primitive.Verification.Inspection).Origin,
                    p.Guarantees, p.Guarantees.Where(g => g.Status != "discharged").Select(g => g.Guarantee).ToList(),
                    "Resolved declaration: operations, kind-module operators and Roslyn type. Support needs accepted verification scenarios and current inspection; a guarantee is discharged only by its static source check, and the others remain outstanding obligations; not machine-checked C# refinement."
                )).ToList(),
                regions, coverage, [.. coverageIssues, .. blocking],
                pins, scenarios.Select(s => new PlannedScenario(
                    s.Id, ProjectInputs.Order(s).Select(stage => new PlannedStage(
                        stage.Id, stage.Kind, stage.DependsOn, stage.TimeoutSeconds, stage.Primitives,
                        stage.Resources,
                        stage.Kind is "tlc" or "trace" ? TlcResources.Effective(stage.Kind, stage.Resources) : null,
                        stage.Kind == "oracle" ? "synchronous-int-bool-adapter; native signature resolution required" :
                            stage.Kind == "synchronization" ? SynchronizationWorkflow.StageCapability :
                            stage.Kind == "csharp-regression" ? "selected console-harness assertions; observed compiler inputs and loaded entry binary; no model conformance" :
                            stage.Kind == "rust-trace" ? RustExecution.Boundary :
                            stage.Kind == "rust-source" ? RustSource.Boundary :
                            VeilChecks.IsStage(stage.Kind) ? VeilChecks.Boundary(stage.Kind) :
                            stage.Kind == "veil-trace" ? "Complete finite native Veil graph and one causally matched C# execution; explicit hidden actions, no general refinement" :
                            stage.Kind == "dafny-verify" ? "native Dafny contracts and assumption audit; no C# correspondence or oracle execution" :
                            stage.Kind == "leancil-verify" ? LeanCilBackend.Boundary :
                            ApalacheInputs.IsStage(stage.Kind) ? "native Apalache " + stage.Kind + "; explicit typed safety scope; no TLC exhaustion, liveness or trace-matching claim" :
                            PInputs.IsStage(stage.Kind) ? "native P " + stage.Kind[2..] + "; explicit claim and approved configuration; no automatic C# refinement" :
                            stage.Kind == "trace" ? "guarded-scalar-entity-observations; explicit handoffs; finite trace only" :
                            stage.Kind == "tlc" ? "finite configured model; fresh JVM; no checkpoint recovery" : "native-resolution",
                            stage.Kind == "tlc" ? stage.Fingerprint ?? 0 : (int?)null,
                            stage.Kind == "tlc" ? StoredOutcomes(path, project, stage, parsed) : null,
                            policy.Requirements.Where(r => r.Scenario == s.Id && r.Stage == stage.Id).ToList(),
                            assumptions.FirstOrDefault(a => a.Scenario == s.Id && a.Stage == stage.Id)
                    )).ToList()
                )).ToList(),
                project.Obligations.Select(o => new PlannedReview(
                    o.Id, o.Origin, Schema.Hash(o), ProjectAcceptance.ReviewStatus(path, project, o.Id),
                    o.Claim, o.Decision)).ToList(),
                "Check coverage maps explicit declarations to required compatible backends, not proofs or inferred TLC properties/fairness. Region summaries are Roslyn source checks; environment obligations are assumptions. Preflight does not discharge reviews or establish milestone acceptance."
            );
            Render(report, options);
            return blocking.Count > 0 ? 1 : coverageIssues.Count == 0 ? 0 : 2;
        }
        if (blocking.Count > 0)
            throw new InputException(Enum.GetValues<ErrorCode>().First(c => c.Id() == blocking[0].Code),
                string.Join("; ", blocking.Select(i => i.Code + ": " + i.Message)));
        if (coverageIssues.Count > 0)
            throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, string.Join("; ", coverageIssues.Select(i => i.Message)));
        if (scenarios.Count != 1) throw new InputException(ErrorCode.InvalidWorkflowInput, "run requires --scenario when the project has multiple scenarios.");
        string output = FilePaths.Full(options.Required("output"));
        if (File.Exists(output) || Directory.Exists(output)) throw new InputException(ErrorCode.InvalidWorkflowInput, "Run output must be a new directory.");
        bool reuse = options.Get("fresh", "false") switch {
            "false" => true, "true" => false,
            _ => throw new InputException(ErrorCode.InvalidWorkflowInput, "--fresh must be true or false.") };
        Directory.CreateDirectory(output);
        WorkflowRun run = new() {
            Project = project.Id, ProjectDirectory = Path.GetDirectoryName(path)!, Scenario = scenarios[0].Id, Fingerprints = pins,
            ProjectSha256 = Files.Hash(path), RequirementsSha256 = Files.Hash(ProjectInputs.Resolve(path, project.Requirements)),
            Primitives = primitives, Assumptions = assumptions
        };
        Files.WriteNew(Path.Combine(output, "expanded-project.json"), ProjectComposition.Expansion(path, project));
        foreach (AnalysisStage stage in ProjectInputs.Order(scenarios[0]))
        {
            if (stage.DependsOn.Any(d => !run.Stages.Any(s => s.Id == d && s.Outcome == "passed")))
            {
                run.Stages.Add(new(stage.Id, stage.Kind, "blocked", "incomplete", "", "", [ErrorCode.DependencyBlocked.Id()], 0,
                    RequestedResources: stage.Resources,
                    Resources: stage.Kind is "tlc" or "trace" ? TlcResources.Effective(stage.Kind, stage.Resources) : null));
                continue;
            }
            Stopwatch clock = Stopwatch.StartNew();
            string directory = Path.Combine(output, stage.Id);
            Directory.CreateDirectory(directory);
            try
            {
                IAnalysisResult result;
                List<StoredStageResult>? stored = null;
                TlcResources? requested = stage.Resources;
                TlcResources? effective = stage.Kind is "tlc" or "trace" ? TlcResources.Effective(stage.Kind, stage.Resources) : null;
                if (stage.Kind == "tlc")
                {
                    TlcStageRun tlc = TlcStage(path, project, stage, directory, run.Fingerprints, reuse, parsed);
                    (result, requested, effective) = (tlc.Result, tlc.Requested, tlc.Effective);
                    stored = tlc.Stored.Count == 0 ? null : tlc.Stored;
                }
                else result = Execute(path, project, stage, directory, run.Fingerprints);
                string evidence = Path.Combine(directory, "result.json");
                Files.WriteNew(evidence, result);
                string outcome = Outcome(stage.Kind, result);
                if (outcome == "incomplete")
                    run.Diagnostics.AddRange(result.Diagnostics.Select(d =>
                        d with { Message = stage.Id + ": " + d.Message }));
                List<string> diagnostics = result.Diagnostics.Select(d => d.Code).ToList();
                run.Stages.Add(new(stage.Id, stage.Kind, outcome == "incomplete" ? "incomplete" : "completed",
                    outcome, Path.GetRelativePath(output, evidence), Files.Hash(evidence), diagnostics, clock.Elapsed.TotalSeconds,
                    result is TlcResult tlcResult ? tlcResult.Statistics : null,
                    requested, effective, stored));
            }
            catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or
                JsonException or System.ComponentModel.Win32Exception or TimeoutException)
            {
                run.Diagnostics.Add(new(ErrorCode.WorkflowStageFailed, stage.Id + ": " + error.Message));
                run.Stages.Add(new(stage.Id, stage.Kind, "incomplete", "incomplete", "", "", [ErrorCode.WorkflowStageFailed.Id()], clock.Elapsed.TotalSeconds,
                    RequestedResources: stage.Resources,
                    Resources: stage.Kind is "tlc" or "trace" ? TlcResources.Effective(stage.Kind, stage.Resources) : null));
            }
        }
        try { IntegratedInputs.CheckPins(run.Fingerprints); }
        catch (InputException error) { run.Diagnostics.Add(new(ErrorCode.WorkflowInputChanged, error.Message)); }
        run.ExecutionStatus = run.Diagnostics.Count == 0 && run.Stages.All(s => s.ExecutionStatus == "completed") ? "completed" : "incomplete";
        Archive(output, run);
        Files.WriteNew(Path.Combine(output, "run.json"), run);
        Render(run, options);
        return run.ExecutionStatus == "completed" ? 0 : 2;
    }

    /// <summary>Preflight pins and resolution. Without a <paramref name="regions"/> collector, blocking region issues throw.</summary>
    private static Dictionary<string, string> Pins(string path, AnalysisProject project, AcceptancePolicy policy, List<AnalysisScenario> scenarios,
        Dictionary<string, TlaDocument>? parsed = null, List<PrimitiveResolution>? primitives = null, List<PlannedRegion>? regions = null,
        List<StageAssumptions>? assumptions = null, List<Issue>? assumptionIssues = null)
    {
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        foreach (var pin in project.Authoring!.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        void Pin(string file) => Files.Pin(pins, file, Files.Hash(file));
        Pin(path);
        Pin(ProjectInputs.Resolve(path, project.Requirements));
        Program.PinTool(pins);
        List<SelectedPrimitive> selectedPrimitives = Primitives.Select(path, project, scenarios.SelectMany(s => s.Stages));
        bool needDafny = false, needJar = selectedPrimitives.Any(p => Path.GetExtension(p.Module) == ".tla"),
            needP = false, needApalache = false;
        List<(ApalacheAnalysis Config, int Timeout)> apalache = [];
        foreach (string reference in project.Compiler.References) Pin(ProjectInputs.Resolve(path, reference));
        foreach (var entry in scenarios.SelectMany(s => s.Stages.Select(stage => (Scenario: s.Id, Stage: stage))))
        {
            AnalysisStage stage = entry.Stage;
            pins[ExecutionSemantics.Key(stage.Kind)] = ExecutionSemantics.Version(stage.Kind);
            if (VeilChecks.IsStage(stage.Kind))
            {
                VeilBackend.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                VeilBackend.PinTools(pins, stage.TimeoutSeconds);
            }
            if (stage.Kind == "veil-trace")
            {
                _ = VeilTraceBackend.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                VeilBackend.PinTools(pins, stage.TimeoutSeconds);
            }
            if (stage.Kind == "lean-verify")
            {
                _ = LeanVerification.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                VeilBackend.PinTools(pins, stage.TimeoutSeconds);
            }
            if (stage.Kind == "leancil-verify")
            {
                string config = ProjectInputs.Resolve(path, stage.Config!);
                LeanCilAnalysis analysis = LeanCilBackend.Load(config, pins);
                _ = LeanCilBackend.Bindings(config, analysis, project.Compiler with {
                    References = project.Compiler.References.Select(r => ProjectInputs.Resolve(path, r)).ToList()
                }, pins);
            }
            if (stage.Kind == "csharp-regression")
                _ = CSharpRegression.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
            if (stage.Kind == "rust-trace")
            {
                RustTraceAnalysis rust = RustTrace.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                needJar |= rust.Backend == "tlc";
                if (rust.Backend == "veil") VeilBackend.PinTools(pins, stage.TimeoutSeconds);
            }
            if (stage.Kind == "rust-source") _ = RustSource.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
            if (stage.Kind == "dafny-verify")
            {
                needDafny = true;
                _ = DafnyAnalysisBackend.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                DafnyBackend.PinDistribution(ProjectInputs.Resolve(path, project.Tools.Dafny!.Path), pins);
            }
            if (ApalacheInputs.IsStage(stage.Kind))
            {
                needApalache = true;
                needJar = true;
                apalache.Add((ApalacheInputs.Load(ProjectInputs.Resolve(path, stage.Config!), pins), stage.TimeoutSeconds));
                ApalacheInputs.PinDistribution(ProjectInputs.Resolve(path, project.Tools.Apalache!.Path), pins);
            }
            if (PInputs.IsStage(stage.Kind))
            {
                needP = true;
                _ = PInputs.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                _ = PProcess.PinCompiler(ProjectInputs.Resolve(path, project.Tools.P!.Path), pins);
            }
            if (stage.Bindings != null)
            {
                IntegratedManifest manifest = IntegratedInputs.Load(ProjectInputs.Resolve(path, stage.Bindings), pins);
                needDafny |= manifest.Bindings.Count > 0;
                needJar |= manifest.Models.Count > 0;
                foreach (string file in manifest.Sources.Concat(manifest.Proofs).Concat(manifest.Models)) Pin(file);
                if (manifest.Models.Count > 0 && project.Tools.Jar == null)
                    throw new InputException(ErrorCode.InvalidWorkflowInput, "A binding manifest selects TLA models without a pinned JAR.");
            }
            if (stage.Scope != null)
                _ = CorrespondenceInputs.Load(ProjectInputs.Resolve(path, stage.Scope), pins);
            if (stage.Kind == "synchronization" && SynchronizationWorkflow.NeedsJar(ProjectInputs.Resolve(path, stage.Scope!), pins))
            {
                needJar = true;
                if (project.Tools.Jar == null)
                    throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "Environment modules and TLA+ targets of a region scope resolve through SANY and require a pinned TLA+ JAR: " + stage.Id);
            }
            if (stage.Sources is { Count: > 0 })
                foreach (string file in Files.Discover(stage.Sources.Select(p => ProjectInputs.Resolve(path, p)).ToList(), ".cs")) Pin(file);
            if (stage.Models is { Count: > 0 })
            {
                needJar = true;
                foreach (string file in Files.Discover(stage.Models.Select(p => ProjectInputs.Resolve(path, p)).ToList(), ".tla")) Pin(file);
            }
            if (stage.Config != null)
            {
                string config = ProjectInputs.Resolve(path, stage.Config);
                Pin(config);
                foreach (AnalysisRequirement requirement in policy.Requirements.Where(r => r.Scenario == entry.Scenario && r.Stage == stage.Id))
                    if (!Files.HashTextFile(config, policy.NormalizedLineHashing).Equals(requirement.ConfigSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InputException(ErrorCode.WorkflowInputChanged, "Configuration differs from the independently approved bounds/properties: " + config);
            }
        }
        foreach (ToolPin tool in new[] { needDafny ? project.Tools.Dafny : null, needJar ? project.Tools.Jar : null,
            needP ? project.Tools.P : null, needApalache ? project.Tools.Apalache : null }.OfType<ToolPin>())
        {
            string file = ProjectInputs.Resolve(path, tool.Path);
            if (tool.Sha256.Length != 64 || tool.Sha256.Any(c => !char.IsAsciiHexDigit(c)) ||
                !Files.Hash(file).Equals(tool.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InputException(ErrorCode.WorkflowInputChanged, "Tool pin mismatch: " + file);
            Pin(file);
        }
        Pin(Executable("dotnet"));
        if (needJar)
            foreach (var pin in JavaToolchain.Resolve().Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        Dictionary<string, TlaDocument> parsedModels = parsed ?? new(FilePaths.Comparer);
        TlaDocument ParsedModel(string file, int timeout, IReadOnlyList<string> modulePath)
        {
            string key = ParseKey(file, modulePath);
            if (!parsedModels.TryGetValue(key, out TlaDocument? model))
            {
                model = TlaBackend.Parse(file, ProjectInputs.Resolve(path, project.Tools.Jar!.Path), timeout, modulePath);
                foreach (var pin in model.DependencyFingerprints) Files.Pin(pins, pin.Key, pin.Value);
                parsedModels.Add(key, model);
            }
            return model;
        }
        foreach (var analysis in apalache)
            ApalacheBackend.RequireSupportedModel(ParsedModel(analysis.Config.Model, analysis.Timeout, []), analysis.Config);
        foreach (AnalysisStage stage in scenarios.SelectMany(s => s.Stages).Where(s => s.Kind == "tlc"))
            RequireTlcModel(ParsedModel(ProjectInputs.Resolve(path, stage.Models![0]), stage.TimeoutSeconds,
                Primitives.ModulePath(path, project, stage)));
        List<PrimitiveResolution> resolved = Primitives.Inspect(path, project, selectedPrimitives, pins,
            (model, modulePath) => ParsedModel(model, scenarios.SelectMany(s => s.Stages).Max(s => s.TimeoutSeconds), modulePath));
        primitives?.AddRange(resolved);
        int timeout = scenarios.SelectMany(s => s.Stages).Max(s => s.TimeoutSeconds);
        List<PlannedRegion> analyzed = [];
        foreach (var (scope, role, stages) in SynchronizationWorkflow.Scopes(path, scenarios))
        {
            Dictionary<string, string> regionPins = new(FilePaths.Comparer);
            SynchronizationRegionReport region = SynchronizationRegion.Analyze(scope,
                project.Compiler.References.Select(p => ProjectInputs.Resolve(path, p)), project.Compiler.Defines,
                project.Compiler.LanguageVersion, regionPins, project.Tools.Jar == null ? null :
                    (model, modulePath) => ParsedModel(model, timeout, modulePath), project.Tools.Jar == null ? null :
                    (model, modulePath) => TlaBackend.Parse(model, ProjectInputs.Resolve(path, project.Tools.Jar.Path), timeout, modulePath),
                includeFrameworkReferences: project.Compiler.IncludeFrameworkReferences, timeout: timeout);
            foreach (var pin in regionPins) Files.Pin(pins, pin.Key, pin.Value);
            analyzed.Add(new(role, stages, region));
        }
        if (regions != null) regions.AddRange(analyzed);
        else if (SynchronizationWorkflow.Blocking(analyzed, resolved) is { Count: > 0 } blocking)
            throw new InputException(Enum.GetValues<ErrorCode>().First(c => c.Id() == blocking[0].Code),
                string.Join("; ", blocking.Select(i => i.Code + ": " + i.Message)));
        List<Issue> modelIssues = [];
        foreach (var entry in scenarios.SelectMany(s => s.Stages.Where(stage => stage.Kind is "tlc" or "trace").Select(stage => (Scenario: s.Id, Stage: stage))))
        {
            AnalysisStage stage = entry.Stage;
            var (stageAssumptions, stageIssues) = ModelAssumptions.Analyze(path, project, entry.Scenario, stage,
                () => ParsedModel(ProjectInputs.Resolve(path, stage.Models![0]), stage.TimeoutSeconds, Primitives.ModulePath(path, project, stage)),
                analyzed);
            modelIssues.AddRange(stageIssues);
            if (stageAssumptions.TemporalProperties.Count > 0 || stageAssumptions.Fairness.Count > 0 || stageAssumptions.Environments.Count > 0)
                assumptions?.Add(stageAssumptions);
        }
        foreach (var entry in scenarios.SelectMany(s => s.Stages.Where(stage => VeilChecks.IsStage(stage.Kind))
            .Select(stage => (Scenario: s.Id, Stage: stage))))
        {
            StageAssumptions stageAssumptions = ModelAssumptions.AnalyzeVeil(entry.Scenario, entry.Stage,
                VeilBackend.Load(ProjectInputs.Resolve(path, entry.Stage.Config!), pins), analyzed);
            if (stageAssumptions.TemporalProperties.Count > 0 || stageAssumptions.Environments.Count > 0)
                assumptions?.Add(stageAssumptions);
        }
        foreach (var entry in scenarios.SelectMany(s => s.Stages.Where(stage => stage.Kind == "veil-trace")
            .Select(stage => (Scenario: s.Id, Stage: stage))))
        {
            StageAssumptions stageAssumptions = ModelAssumptions.AnalyzeVeilTrace(entry.Scenario, entry.Stage, analyzed);
            if (stageAssumptions.Environments.Count > 0)
                assumptions?.Add(stageAssumptions);
        }
        if (assumptionIssues != null) assumptionIssues.AddRange(modelIssues);
        else if (modelIssues.Count > 0)
            throw new InputException(Enum.GetValues<ErrorCode>().First(c => c.Id() == modelIssues[0].Code),
                string.Join("; ", modelIssues.Select(i => i.Code + ": " + i.Message)));
        foreach (AnalysisStage stage in scenarios.SelectMany(s => s.Stages)
            .Where(s => s.Primitives != null && (s.Kind is "tlc" or "trace")))
        {
            TlaDocument consumer = ParsedModel(ProjectInputs.Resolve(path, stage.Models![0]), stage.TimeoutSeconds,
                Primitives.ModulePath(path, project, stage));
            foreach (string module in Primitives.Direct(path, project, stage))
                if (!consumer.DependencyFingerprints.ContainsKey(module))
                    throw new InputException(ErrorCode.InvalidWorkflowInput,
                        "Consumer model must import the kind module of each primitive it uses: " + stage.Id + ": " + module);
        }
        foreach (AnalysisStage stage in scenarios.SelectMany(s => s.Stages)
            .Where(s => s.Primitives != null && (VeilChecks.IsStage(s.Kind) || s.Kind == "veil-trace")))
        {
            string scopePath, targetId;
            if (stage.Kind == "veil-trace")
            {
                VeilTraceAnalysis trace = VeilTraceBackend.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                (scopePath, targetId) = (trace.Scope, trace.Target);
            }
            else
            {
                VeilAnalysis analysis = VeilBackend.Load(ProjectInputs.Resolve(path, stage.Config!), pins);
                (scopePath, targetId) = (analysis.Scope, analysis.Target);
            }
            FormalTarget target = CorrespondenceInputs.Target(CorrespondenceInputs.Load(scopePath, pins),
                targetId, "veil");
            string model = target.Inputs[0];
            string work = Directory.CreateTempSubdirectory("tlalink-veil-preflight-").FullName;
            try
            {
                List<string> modules = VeilPrimitiveKinds.Prepare(scopePath,
                    stage.Primitives!.SelectMany(p => p.Ids), work, pins, target.Inputs.Skip(1));
                List<SelectedPrimitive> kinds = Primitives.Select(path, project, [stage]);
                NativeLinkIndex links = VeilBackend.Index(model, work, stage.TimeoutSeconds, pins);
                VeilPrimitiveNative native = VeilPrimitiveKinds.IndexModel(work, stage.TimeoutSeconds, pins);
                if (modules.Any(m => !native.Imports.Contains(m, StringComparer.Ordinal)) ||
                    native.Imports.Any(m => m is not ("Init" or "Veil") && !modules.Contains(m, StringComparer.Ordinal)) ||
                    VeilPrimitiveInstances.Parse(model, Files.ReadPinned(model, pins), links.Spans)
                        .Any(i => !kinds.Any(k => Path.GetFileNameWithoutExtension(k.Module) ==
                            i.Instance.KindInstance && native.States.SingleOrDefault(s => s.Name == i.Instance.Model)
                                is { } state && VeilPrimitiveInstances.TypeMatches(k.Primitive, i.Instance.KindInstance,
                                    state, i.Instance.Index?.Count ?? 0))))
                    throw new InputException(ErrorCode.InvalidWorkflowInput,
                        "Veil primitive instances and imported kind modules do not match the selected stage: " + stage.Id);
            }
            finally
            {
                for (int retry = 0; ; retry++)
                    try { Directory.Delete(work, true); break; }
                    catch (IOException) when (OperatingSystem.IsWindows() && retry < 10) { Thread.Sleep(100); }
            }
        }
        IntegratedInputs.CheckPins(pins);
        return pins;
    }

    internal static string ParseKey(string model, IReadOnlyList<string> modulePath) =>
        modulePath.Count == 0 ? model : model + "|" + string.Join("|", modulePath);

    internal static string Executable(string name)
    {
        if (name is "java" or "javac")
        {
            JavaInstallation java = JavaToolchain.Resolve();
            return name == "java" ? java.Java : java.Javac;
        }
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (string extension in OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd" } : new[] { "" })
            {
                string candidate = Path.Combine(folder.Trim('"'), name + extension);
                if (File.Exists(candidate)) return FilePaths.Full(candidate);
            }
        throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "Required executable not on PATH: " + name);
    }

    private static IAnalysisResult Execute(string path, AnalysisProject project, AnalysisStage stage, string output, Dictionary<string, string> pins)
    {
        List<string> arguments = [];
        void Scope(string option, IEnumerable<string> paths)
        {
            foreach (string item in paths) arguments.AddRange([option, ProjectInputs.Resolve(path, item)]);
        }
        void Compiler()
        {
            arguments.AddRange(["--language-version", project.Compiler.LanguageVersion,
                "--framework-references", project.Compiler.FrameworkReferences]);
            Scope("--reference", project.Compiler.References);
            foreach (string define in project.Compiler.Defines ?? []) arguments.AddRange(["--define", define]);
        }
        void Jar() => arguments.AddRange(["--jar", ProjectInputs.Resolve(path, project.Tools.Jar!.Path)]);
        if (stage.Kind == "lean-verify")
            return LeanVerification.Run(ProjectInputs.Resolve(path, stage.Config!), Path.Combine(output, "engine"), stage.TimeoutSeconds);
        if (stage.Kind == "leancil-verify")
        {
            LeanCilResult leanCil = LeanCilBackend.Check(ProjectInputs.Resolve(path, stage.Config!),
                Path.Combine(output, "engine"), stage.TimeoutSeconds, project.Compiler with {
                    References = project.Compiler.References.Select(r => ProjectInputs.Resolve(path, r)).ToList()
                });
            MergePins(leanCil, pins);
            return leanCil;
        }
        if (stage.Kind == "rust-trace")
        {
            RustTraceResult rust = RustTrace.Check(ProjectInputs.Resolve(path, stage.Config!),
                project.Tools.Jar == null ? "" : ProjectInputs.Resolve(path, project.Tools.Jar.Path), Path.Combine(output, "engine"),
                stage.TimeoutSeconds, stage.Arguments ?? []);
            MergePins(rust, pins);
            return rust;
        }
        if (stage.Kind == "rust-source")
        {
            RustSourceResult rust = RustSource.Check(ProjectInputs.Resolve(path, stage.Config!),
                Path.Combine(output, "engine"), stage.TimeoutSeconds);
            MergePins(rust, pins);
            return rust;
        }
        if (VeilChecks.IsStage(stage.Kind))
        {
            arguments.AddRange(["veil", "check", "--config", ProjectInputs.Resolve(path, stage.Config!),
                "--output", Path.Combine(output, "engine")]);
            Compiler();
        }
        else if (stage.Kind == "veil-trace") return VeilTrace(path, project, stage, output, pins);
        else if (stage.Kind is "csharp-regression" or "dafny-verify")
        {
            arguments.AddRange(stage.Kind == "csharp-regression" ? ["regression", "check"] : ["dafny", "check"]);
            arguments.AddRange(["--config", ProjectInputs.Resolve(path, stage.Config!), "--output", Path.Combine(output, "engine")]);
            if (stage.Kind == "dafny-verify")
                arguments.AddRange(["--dafny", ProjectInputs.Resolve(path, project.Tools.Dafny!.Path)]);
        }
        else if (ApalacheInputs.IsStage(stage.Kind))
        {
            arguments.AddRange(["apalache", "check"]);
            arguments.AddRange(["--config", ProjectInputs.Resolve(path, stage.Config!),
                "--apalache", ProjectInputs.Resolve(path, project.Tools.Apalache!.Path),
                "--output", Path.Combine(output, "engine")]);
            Jar();
        }
        else if (PInputs.IsStage(stage.Kind))
        {
            arguments.AddRange(stage.Kind == "p-inspect" ? ["p", "inspect"] : ["p", "check"]);
            arguments.AddRange(["--config", ProjectInputs.Resolve(path, stage.Config!),
                "--p", ProjectInputs.Resolve(path, project.Tools.P!.Path), "--output", Path.Combine(output, "engine")]);
            Compiler();
        }
        else if (stage.Kind is "inspect" or "verify" or "oracle")
        {
            arguments.AddRange(stage.Kind switch { "inspect" => ["integrated", "inspect"], "verify" => ["integrated", "verify"], _ => ["integrated", "test"] });
            string bindings = ProjectInputs.Resolve(path, stage.Bindings!);
            IntegratedManifest manifest = IntegratedInputs.Load(bindings, pins);
            arguments.AddRange(["--bindings", bindings, "--output", Path.Combine(output, "engine")]);
            if (manifest.Bindings.Count > 0)
                arguments.AddRange(["--dafny", ProjectInputs.Resolve(path, project.Tools.Dafny!.Path)]);
            if (project.Tools.Jar != null) Jar();
            Compiler();
        }
        else if (stage.Kind == "synchronization")
        {
            string scope = ProjectInputs.Resolve(path, stage.Scope!);
            arguments.AddRange(["synchronization", "check", "--scope", scope]);
            Compiler();
            if (SynchronizationWorkflow.NeedsJar(scope, new(FilePaths.Comparer))) Jar();
        }
        else if (stage.Kind == "tlc") throw new InvalidOperationException("TLC stages execute through the result-store path.");
        else if (stage.Kind == "trace") return Trace(path, project, stage, output, pins);
        else
        {
            arguments.AddRange(["tla", "inputs"]);
            Scope("--model", stage.Models!);
            Jar();
        }
        arguments.AddRange(["--timeout", stage.TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        if (arguments[0] is "veil" or "integrated")
            arguments.AddRange(["--annotation-version", project.AnnotationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        IAnalysisResult result = AnalysisDocuments.Read(InvokeCli(arguments, output, stage.TimeoutSeconds * 8));
        MergePins(result, pins);
        return result;
    }

    private static IAnalysisResult Trace(string path, AnalysisProject project, AnalysisStage stage, string output, Dictionary<string, string> pins)
    {
        string generated = Path.Combine(output, "generated");
        List<string> args = ["tla", "instrument", "--annotation-version", project.AnnotationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--output", generated, "--jar", ProjectInputs.Resolve(path, project.Tools.Jar!.Path),
            "--scope", ProjectInputs.Resolve(path, stage.Scope!), "--target", stage.Target!,
            "--model", ProjectInputs.Resolve(path, stage.Models![0]), "--timeout", stage.TimeoutSeconds.ToString()];
        foreach (string source in stage.Sources!) args.AddRange(["--source", ProjectInputs.Resolve(path, source)]);
        List<string> modulePath = Primitives.ModulePath(path, project, stage);
        foreach (string directory in modulePath) args.AddRange(["--module-path", directory]);
        foreach (string reference in project.Compiler.References) args.AddRange(["--reference", ProjectInputs.Resolve(path, reference)]);
        foreach (string define in project.Compiler.Defines ?? []) args.AddRange(["--define", define]);
        args.AddRange(["--language-version", project.Compiler.LanguageVersion]);
        if (project.Compiler.AssemblyName != null)
            args.AddRange(["--assembly-name", project.Compiler.AssemblyName]);
        if (project.Compiler.PublicKey != null)
            args.AddRange(["--public-key", project.Compiler.PublicKey]);
        JsonElement instrumentJson = InvokeCli(args, Path.Combine(output, "instrument"), stage.TimeoutSeconds * 4);
        if (instrumentJson.GetProperty("kind").GetString() == "command-error")
            return AnalysisDocuments.Deserialize<CommandFailure>(instrumentJson);
        Files.RequireSchema(instrumentJson, "instrumentation-manifest");
        InstrumentManifest instrument = AnalysisDocuments.Deserialize<InstrumentManifest>(instrumentJson);
        foreach (var pin in instrument.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        XElement properties = new("PropertyGroup", new XElement("OutputType", "Exe"), new XElement("TargetFramework", "net10.0"),
            new XElement("LangVersion", "14"), new XElement("Nullable", "enable"), new XElement("AllowUnsafeBlocks", "true"),
            new XElement("CheckForOverflowUnderflow", "false"), new XElement("EnableDefaultCompileItems", "false"));
        if (project.Compiler.Defines != null)
        {
            properties.Add(new XElement("DisableImplicitFrameworkDefines", "true"));
            properties.Add(new XElement("DefineConstants", string.Join(";", project.Compiler.Defines)));
        }
        if (project.Compiler.AssemblyName != null)
            properties.Add(new XElement("AssemblyName", project.Compiler.AssemblyName));
        if (project.Compiler.PublicKey != null)
        {
            string key = Path.Combine(generated, "TlaLink.PublicKey.snk");
            File.WriteAllBytes(key, Convert.FromHexString(project.Compiler.PublicKey));
            properties.Add(new XElement("AssemblyOriginatorKeyFile", key));
            properties.Add(new XElement("SignAssembly", "true"));
            properties.Add(new XElement("DelaySign", "true"));
        }

        XElement items = new("ItemGroup", instrument.GeneratedFiles.Keys.Where(p => Path.GetExtension(p) == ".cs")
            .Select(p => new XElement("Compile", new XAttribute("Include", p))));
        foreach (string reference in project.Compiler.References)
            items.Add(new XElement("Reference", new XAttribute("Include", Path.GetFileNameWithoutExtension(reference)),
                new XElement("HintPath", ProjectInputs.Resolve(path, reference))));
        string executable = Path.Combine(generated, "Capture.csproj");
        new XDocument(new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), properties, items)).Save(executable);
        string config = Path.Combine(generated, "NuGet.Config");
        new XDocument(new XElement("configuration", new XElement("packageSources", new XElement("clear")))).Save(config);
        Invoke(Executable("dotnet"), ["restore", executable, "--configfile", config, "--nologo", "-p:NuGetAudit=false"],
            output, stage.TimeoutSeconds, "restore");
        string trace = Path.Combine(output, "trace.json");
        string execution = Path.Combine(output, "execution");
        args = ["tla", "execute", "--manifest", Path.Combine(generated, "bindings.json"), "--project", executable,
            "--trace", trace, "--output", execution, "--timeout", stage.TimeoutSeconds.ToString()];
        foreach (string arg in stage.Arguments ?? []) args.AddRange(["--arg", arg]);
        JsonElement receipt = InvokeCli(args, Path.Combine(output, "execute"), stage.TimeoutSeconds * 4);
        if (receipt.GetProperty("kind").GetString() == "command-error")
            return AnalysisDocuments.Deserialize<CommandFailure>(receipt);
        Files.RequireSchema(receipt, "execution-receipt");
        _ = AnalysisDocuments.Deserialize<ExecutionReceipt>(receipt);
        if (!File.Exists(Path.Combine(execution, "execution.json")))
            throw new InputException(ErrorCode.InvalidCommandOutput, "Execution did not publish its receipt.");
        List<string> validation = ["tla", "validate-trace", "--annotation-version", project.AnnotationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--scope", ProjectInputs.Resolve(path, stage.Scope!), "--target", stage.Target!,
            "--manifest", Path.Combine(generated, "bindings.json"),
            "--trace", trace, "--execution", Path.Combine(execution, "execution.json"),
            "--model", ProjectInputs.Resolve(path, stage.Models[0]), "--config", ProjectInputs.Resolve(path, stage.Config!),
            "--jar", ProjectInputs.Resolve(path, project.Tools.Jar!.Path), "--output", Path.Combine(output, "validation"),
            "--timeout", stage.TimeoutSeconds.ToString()];
        if (stage.Resources is { } resources)
            validation.AddRange(["--workers", resources.WorkerArgument, "--max-heap-mib", resources.MaxHeapMib.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        foreach (string directory in modulePath) validation.AddRange(["--module-path", directory]);
        IAnalysisResult result = AnalysisDocuments.Read(InvokeCli(validation, Path.Combine(output, "validate"), stage.TimeoutSeconds * 4));
        MergePins(result, pins);
        return result;
    }

    private static IAnalysisResult VeilTrace(string path, AnalysisProject project, AnalysisStage stage,
        string output, Dictionary<string, string> pins)
    {
        string config = ProjectInputs.Resolve(path, stage.Config!);
        string generatedRoot = Path.Combine(output, "instrumented");
        List<string> args = ["veil", "instrument", "--annotation-version", project.AnnotationVersion.ToString(),
            "--config", config, "--output", generatedRoot, "--timeout", stage.TimeoutSeconds.ToString()];
        void Compiler(List<string> command)
        {
            foreach (string reference in project.Compiler.References)
                command.AddRange(["--reference", ProjectInputs.Resolve(path, reference)]);
            foreach (string define in project.Compiler.Defines ?? []) command.AddRange(["--define", define]);
            command.AddRange(["--language-version", project.Compiler.LanguageVersion,
                "--framework-references", project.Compiler.FrameworkReferences]);
            if (project.Compiler.AssemblyName != null)
                command.AddRange(["--assembly-name", project.Compiler.AssemblyName]);
            if (project.Compiler.PublicKey != null)
                command.AddRange(["--public-key", project.Compiler.PublicKey]);
        }
        Compiler(args);
        JsonElement instrumentJson = InvokeCli(args, Path.Combine(output, "instrument"), stage.TimeoutSeconds * 4);
        if (instrumentJson.GetProperty("kind").GetString() == "command-error")
            return AnalysisDocuments.Deserialize<CommandFailure>(instrumentJson);
        Files.RequireSchema(instrumentJson, "instrumentation-manifest");
        InstrumentManifest instrument = AnalysisDocuments.Deserialize<InstrumentManifest>(instrumentJson);
        foreach (var pin in instrument.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        string generated = Path.Combine(generatedRoot, "generated");
        XElement properties = new("PropertyGroup", new XElement("OutputType", "Exe"), new XElement("TargetFramework", "net10.0"),
            new XElement("LangVersion", "14"), new XElement("Nullable", "enable"), new XElement("AllowUnsafeBlocks", "true"),
            new XElement("CheckForOverflowUnderflow", "false"), new XElement("EnableDefaultCompileItems", "false"));
        if (project.Compiler.Defines != null)
        {
            properties.Add(new XElement("DisableImplicitFrameworkDefines", "true"));
            properties.Add(new XElement("DefineConstants", string.Join(";", project.Compiler.Defines)));
        }
        if (project.Compiler.AssemblyName != null)
            properties.Add(new XElement("AssemblyName", project.Compiler.AssemblyName));
        if (project.Compiler.PublicKey != null)
        {
            string key = Path.Combine(generated, "TlaLink.PublicKey.snk");
            File.WriteAllBytes(key, Convert.FromHexString(project.Compiler.PublicKey));
            properties.Add(new XElement("AssemblyOriginatorKeyFile", key));
            properties.Add(new XElement("SignAssembly", "true"));
            properties.Add(new XElement("DelaySign", "true"));
        }
        XElement items = new("ItemGroup", instrument.GeneratedFiles.Keys.Where(p => Path.GetExtension(p) == ".cs")
            .Select(p => new XElement("Compile", new XAttribute("Include", p))));
        foreach (string reference in project.Compiler.References)
            items.Add(new XElement("Reference", new XAttribute("Include", Path.GetFileNameWithoutExtension(reference)),
                new XElement("HintPath", ProjectInputs.Resolve(path, reference))));
        string executable = Path.Combine(generated, "Capture.csproj");
        new XDocument(new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), properties, items)).Save(executable);
        string nuget = Path.Combine(generated, "NuGet.Config");
        new XDocument(new XElement("configuration", new XElement("packageSources", new XElement("clear")))).Save(nuget);
        Invoke(Executable("dotnet"), ["restore", executable, "--configfile", nuget, "--nologo", "-p:NuGetAudit=false"],
            output, stage.TimeoutSeconds, "restore");
        string trace = Path.Combine(output, "trace.json");
        string execution = Path.Combine(output, "execution");
        args = ["tla", "execute", "--manifest", Path.Combine(generated, "bindings.json"), "--project", executable,
            "--trace", trace, "--output", execution, "--timeout", stage.TimeoutSeconds.ToString()];
        foreach (string arg in stage.Arguments ?? []) args.AddRange(["--arg", arg]);
        JsonElement receipt = InvokeCli(args, Path.Combine(output, "execute"), stage.TimeoutSeconds * 4);
        if (receipt.GetProperty("kind").GetString() == "command-error")
            return AnalysisDocuments.Deserialize<CommandFailure>(receipt);
        Files.RequireSchema(receipt, "execution-receipt");
        _ = AnalysisDocuments.Deserialize<ExecutionReceipt>(receipt);
        args = ["veil", "validate-trace", "--annotation-version", project.AnnotationVersion.ToString(),
            "--config", config, "--manifest", Path.Combine(generated, "bindings.json"),
            "--trace", trace, "--execution", Path.Combine(execution, "execution.json"),
            "--output", Path.Combine(output, "engine"), "--timeout", stage.TimeoutSeconds.ToString()];
        Compiler(args);
        IAnalysisResult result = AnalysisDocuments.Read(InvokeCli(args, Path.Combine(output, "validate"),
            stage.TimeoutSeconds * 4));
        MergePins(result, pins);
        return result;
    }

    internal static string Outcome(string kind, IAnalysisResult result)
    {
        string? expectedKind = kind switch {
            "csharp-regression" => "csharp-regression-result", "dafny-verify" => "dafny-result",
            "lean-verify" => "lean-verification-result",
            "leancil-verify" => "leancil-result",
            "tlc" => "tlc-result", "trace" => "trace-validation", "rust-trace" => "rust-trace-result",
            "rust-source" => "rust-source-result",
            "synchronization" => "synchronization-result", _ => null };
        if (kind == "veil-trace") expectedKind = "veil-trace-result";
        if (expectedKind != null && result.Kind != expectedKind) return "incomplete";
        if (VeilChecks.IsStage(kind) && !AnalysisDocuments.MatchesStage(kind, result)) return "incomplete";
        if (ApalacheInputs.IsStage(kind) && result.Kind != "apalache-result") return "incomplete";
        if (PInputs.IsStage(kind) && result.Kind != "p-result") return "incomplete";
        return result.Status switch { "passed" or "ready" or "conforms" => "passed", "rejected" => "rejected", _ => "incomplete" };
    }

    private static void MergePins(IAnalysisResult result, Dictionary<string, string> pins)
    {
        if (result is IInputEvidence evidence)
            foreach (var pin in evidence.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
    }

    private static JsonElement InvokeCli(List<string> arguments, string output, int timeout)
    {
        // Project inputs can exceed the platform command-line limit, so the child reads its arguments from a file.
        string file = Path.Combine(output, "command.arguments.json");
        Files.WriteNew(file, new CommandArguments(Schema.Version, "command-arguments", arguments));
        List<string> command = [.. CliHost ?? [typeof(Program).Assembly.Location], "@" + file];
        var execution = Invoke(CurrentDotNetHost(), command, output, timeout, "command", allowFailure: true);
        try
        {
            using JsonDocument document = JsonDocument.Parse(execution.Text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            JsonElement result = document.RootElement.Clone();
            _ = AnalysisDocuments.Kind(result);
            return result;
        }
        catch (JsonException error) { throw new InputException(ErrorCode.InvalidCommandOutput, "Invalid command output; see command.log: " + error.Message); }
    }

    /// <summary>
    /// The muxer of the running runtime, so a child command sees the same runtime and reference set as this
    /// process. Resolving "dotnet" from PATH can select another installation and change pinned inputs mid-run.
    /// </summary>
    private static string CurrentDotNetHost()
    {
        string? process = Environment.ProcessPath;
        if (process != null && Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return process;
        // An apphost (tool or test runner): the muxer sits above shared/Microsoft.NETCore.App/<version>.
        string root = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        string muxer = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(muxer) ? muxer : Executable("dotnet");
    }

    internal static (int ExitCode, string Text) Invoke(string executable, List<string> arguments, string output,
        int timeout, string label, bool allowFailure = false, IReadOnlyDictionary<string, string>? environment = null)
    {
        Directory.CreateDirectory(output);
        Files.WriteNew(Path.Combine(output, label + ".invocation.json"), new NativeProcessInvocation(
            Schema.Version, "process-invocation", executable, arguments, output, timeout));
        ProcessStartInfo start = new(executable) { WorkingDirectory = output, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var entry in environment ?? new Dictionary<string, string>())
            start.Environment[entry.Key] = entry.Value;
        if (JavaToolchain.IsJavaLauncher(executable)) JavaToolchain.RemoveAmbientOptions(start);
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InputException(ErrorCode.WorkflowStageFailed, "Could not start " + executable);
        // Long native searches stream their progress into the log while running.
        using StreamWriter log = new(new FileStream(Path.Combine(output, label + ".log"), FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        System.Text.StringBuilder captured = new();
        Task stdout = Task.Run(async () =>
        {
            char[] buffer = new char[8192];
            int read;
            while ((read = await process.StandardOutput.ReadAsync(buffer)) > 0)
            {
                captured.Append(buffer, 0, read);
                log.Write(buffer, 0, read);
            }
        });
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        bool finished = process.WaitForExit(checked(timeout * 1000));
        if (!finished) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
        stdout.GetAwaiter().GetResult();
        string text = captured.ToString();
        string errors = stderr.GetAwaiter().GetResult();
        log.Write("\n" + errors);
        if (!finished) throw new InputException(ErrorCode.InvalidArchivePath, "Process deadline exceeded; see " + label + ".log");
        if (process.ExitCode != 0 && !allowFailure)
            throw new InputException(ErrorCode.WorkflowStageFailed, "Process failed (" + process.ExitCode + "); see " + label + ".log");
        return (process.ExitCode, text);
    }

    private static void Archive(string output, WorkflowRun run)
    {
        string archive = Path.Combine(output, "inputs");
        Directory.CreateDirectory(archive);
        foreach (var pin in run.Fingerprints.Where(p => FilePaths.IsAbsolute(p.Key)))
        {
            string copy = Path.Combine(archive, pin.Value);
            if (!File.Exists(copy)) File.Copy(pin.Key, copy);
            if (Files.Hash(copy) != pin.Value)
                throw new InputException(ErrorCode.WorkflowInputChanged, "Input changed before archiving: " + pin.Key);
        }
        foreach (string file in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(output, file);
            if (!relative.Split(Path.DirectorySeparatorChar).Contains("inputs"))
                run.Artifacts.Add(relative, Files.Hash(file));
        }
    }

    internal static void Render(object result, CliOptions options, AcceptanceWorklist? worklist = null)
    {
        if (options.Get("format", "json") == "summary") Console.WriteLine(CommandSummary.Create(result, options, worklist).ToJsonString(Files.Json));
        else if (options.Get("format", "json") == "json") Console.WriteLine(JsonSerializer.Serialize(result, Files.Json));
        else
        {
            CommandSummaryResult summary = CommandSummary.Create(result, options);
            Console.WriteLine($"{summary.ResultKind} (schema {Schema.Version})");
            void Field(string name, string? value)
            {
                if (value != null) Console.WriteLine(name + ": " + value);
            }
            switch (summary)
            {
                case ProjectPlanSummary plan:
                    Field("project", plan.Project); Field("status", plan.Status);
                    foreach (PlannedScenarioSummary scenario in plan.Scenarios)
                    {
                        Field("scenario", scenario.Id);
                        foreach (PlannedStageSummary stage in scenario.Stages)
                        {
                            Console.WriteLine($"  {stage.Id}: {stage.Kind}");
                            if (stage.DependsOn.Count > 0) Console.WriteLine("    requires: " + string.Join(", ", stage.DependsOn));
                        }
                    }
                    foreach (PlannedPrimitiveView primitive in plan.Primitives)
                        Console.WriteLine($"primitive {primitive.Id}: {primitive.PrimitiveKind}; inspection {primitive.InspectionStatus}; " +
                            $"outstanding guarantees {primitive.OutstandingGuarantees.Count}");
                    foreach (RegionSummary region in plan.Regions)
                        Console.WriteLine($"region {region.Scope}: {region.Status} ({region.Role}); {region.Diagnostics.Count} diagnostics");
                    foreach (PlannedReview review in plan.ReviewStatus)
                    {
                        Console.WriteLine($"review {review.Id}: {review.Status}");
                        if (review.Decision != null && review.Status != "accepted")
                        {
                            Console.WriteLine("  human decision: " + review.Decision.Question);
                            foreach (DecisionOption option in review.Decision.Options)
                                Console.WriteLine($"    {option.Id}: {option.Label} - {option.Consequence}");
                            Console.WriteLine("  recommendation: " + review.Decision.RecommendedOption +
                                " - " + review.Decision.Recommendation);
                        }
                    }
                    break;
                case WorkflowRunSummary run:
                    Field("project", run.Project); Field("scenario", run.Scenario);
                    Field("execution_status", run.ExecutionStatus); Field("acceptance_status", run.AcceptanceStatus);
                    foreach (WorkflowStageSummary stage in run.Stages)
                    {
                        Console.WriteLine($"  {stage.Id}: {stage.Outcome}");
                        if (stage.Evidence.Length > 0) Console.WriteLine("    evidence: " + stage.Evidence);
                    }
                    break;
                case AcceptanceSummary acceptance:
                    Field("project", acceptance.Project); Field("scenario", acceptance.Scenario);
                    Field("execution_status", acceptance.ExecutionStatus); Field("archive_status", acceptance.ArchiveStatus);
                    Field("current_applicability", acceptance.CurrentApplicability); Field("acceptance_status", acceptance.AcceptanceStatus);
                    Field("changed_review_inputs", acceptance.ChangedReviewInputs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    foreach (RequirementSummary requirement in acceptance.Requirements)
                        Console.WriteLine($"requirement {requirement.Id}: {requirement.Status}");
                    foreach (AcceptancePrimitive primitive in acceptance.Primitives)
                        Console.WriteLine($"primitive {primitive.Id}: {primitive.SupportStatus}");
                    break;
                case EvidenceInspectionSummary inspection:
                    Field("archive_status", inspection.ArchiveStatus); Field("current_applicability", inspection.CurrentApplicability);
                    Field("acceptance_status", inspection.AcceptanceStatus); Field("status", inspection.Status);
                    break;
                case RecordedReviewSummary review:
                    Field("path", review.Path);
                    break;
                case SchemaSummary schema:
                    Field("status", schema.Status); Field("path", schema.Path);
                    break;
                case TextPinSummary pin:
                    Field("path", pin.Path); Field("normalized_line_hashing", pin.NormalizedLineHashing ? "true" : "false");
                    Field("sha256", pin.Sha256);
                    break;
                default:
                    Console.WriteLine(summary.ToJsonString());
                    break;
            }
            IEnumerable<Issue> diagnostics = result switch {
                IAnalysisResult analysis => analysis.Diagnostics,
                ProjectPlan plan => plan.Diagnostics,
                AcceptanceResult acceptance => acceptance.Diagnostics,
                WorkflowRun run => run.Diagnostics,
                SourceInventoryResult inventory => inventory.Diagnostics,
                SourceSymbolsResult symbols => symbols.Diagnostics,
                StageEvidenceInspection inspection => inspection.Diagnostics,
                IntegratedEvidenceInspection inspection => inspection.Diagnostics,
                PEvidenceResult inspection => inspection.Diagnostics,
                _ => []
            };
            foreach (Issue diagnostic in diagnostics)
                Console.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
            if (options.Optional("output") is string output) Console.WriteLine("output: " + FilePaths.Full(output));
        }
    }

}
