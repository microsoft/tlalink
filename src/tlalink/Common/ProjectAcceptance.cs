using System.Text.Json;

namespace TlaLink;

public static class ProjectAcceptance
{
    public static int Run(string path, AnalysisProject project, AcceptancePolicy policy, CliOptions options)
    {
        var evaluation = Evaluate(path, project, policy, FilePaths.Full(options.Required("run")));
        if (options.Optional("output") is string output) Files.WriteNew(FilePaths.Full(output), evaluation.Report);
        ProjectWorkflow.Render(evaluation.Report, options, evaluation.Worklist);
        return evaluation.ExitCode;
    }

    internal static (AcceptanceResult Report, int ExitCode, AcceptanceWorklist Worklist) Evaluate(string path, AnalysisProject project, AcceptancePolicy policy, string directory,
        HashSet<string>? supporting = null)
    {
        supporting ??= new(StringComparer.Ordinal);
        string runPath = Path.Combine(directory, "run.json");
        WorkflowRun run = ProjectInputs.Read<WorkflowRun>(runPath);
        if (run.SchemaVersion != Schema.Version || run.Kind != "analysis-run")
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Expected a current analysis-run document.");
        List<Issue> issues = [];
        HashSet<Issue> groupedDiagnostics = new(ReferenceEqualityComparer.Instance);
        void Error(ErrorCode code, string message, bool grouped = false)
        {
            Issue issue = new(code, message);
            issues.Add(issue);
            if (grouped) groupedDiagnostics.Add(issue);
        }
        Dictionary<string, string> recordedPaths = new(FilePaths.Comparer);
        foreach (var pin in run.Fingerprints.Where(p => FilePaths.IsAbsolute(p.Key)))
            if (!recordedPaths.TryAdd(pin.Key, pin.Value))
                Error(ErrorCode.WorkflowProvenanceInconsistent, "Run contains aliased input paths: " + pin.Key);
        issues.AddRange(ProjectComposition.ValidateArchive(path, project, run, directory, out AnalysisProject? archivedProject));
        WorkflowPolicyComparison.Result comparison;
        try { comparison = WorkflowPolicyComparison.Compare(path, project, policy, run, directory, archivedProject); }
        catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or JsonException)
        {
            Error(error is InputException { Code: ErrorCode.WorkflowEvidenceStale }
                ? ErrorCode.WorkflowEvidenceStale : ErrorCode.WorkflowProvenanceInconsistent,
                "Policy comparison: " + error.Message);
            comparison = new(new("unavailable", new(run.ProjectSha256, run.RequirementsSha256, null),
                new(project.Authoring!.Fingerprints[path], null, null),
                null, null, ["archive-validation"], "Policy comparison did not complete."), new(FilePaths.Comparer));
        }
        if (comparison.Report.Status is "incompatible" or "unavailable")
            Error(ErrorCode.WorkflowProjectChanged, "Execution/policy reassessment blocked: " +
                string.Join(", ", comparison.Report.ChangedAreas) + ".");
        AnalysisScenario? scenario = project.Scenarios.SingleOrDefault(s => s.Id == run.Scenario);
        if (scenario == null) throw new InputException(ErrorCode.WorkflowProjectChanged, "Run scenario does not exist in this project.");
        List<SelectedPrimitive> selectedPrimitives = Primitives.Select(path, project, scenario.Stages);
        string RecordedPath(string file) => FilePaths.Full(Primitives.ReviewPath(path, file), run.ProjectDirectory);
        if (run.Primitives.Count != selectedPrimitives.Count ||
            selectedPrimitives.Any(s => run.Primitives.Count(r =>
                FilePaths.Comparer.Equals(r.Scope, RecordedPath(s.Scope)) &&
                FilePaths.Comparer.Equals(r.Manifest, RecordedPath(s.Manifest)) &&
                FilePaths.Comparer.Equals(r.Module, RecordedPath(s.Module)) &&
                Schema.Hash(r.Primitive) == Schema.Hash(s.Primitive)) != 1))
            Error(ErrorCode.WorkflowStageInconsistent, "Run primitives differ from the declared primitive uses.");
        foreach (SelectedPrimitive primitive in selectedPrimitives)
            foreach (string input in Primitives.Inputs(primitive))
                if (!recordedPaths.ContainsKey(RecordedPath(input)))
                    Error(ErrorCode.WorkflowProvenanceInconsistent, "Run is missing a primitive input pin: " + input);
        List<GuaranteeStatus> RecordedGuarantees(SelectedPrimitive primitive) =>
            run.Primitives.FirstOrDefault(r => r.Primitive.Id == primitive.Primitive.Id)?.Guarantees ?? [];
        foreach (SelectedPrimitive primitive in selectedPrimitives)
        {
            List<GuaranteeStatus> guarantees = RecordedGuarantees(primitive);
            if (!guarantees.Select(g => g.Guarantee).SequenceEqual(primitive.Primitive.Guarantees ?? []))
                Error(ErrorCode.WorkflowStageInconsistent, "Run guarantee checks differ from the declared guarantees of " + primitive.Primitive.Id + ".");
            foreach (GuaranteeStatus failed in guarantees.Where(g => g.Status == "failed"))
                Error(ErrorCode.GuaranteeCheckFailed, "Primitive " + primitive.Primitive.Id + " claims " + failed.Guarantee +
                    " but its static check failed: " + string.Join("; ", failed.Findings));
        }
        Dictionary<string, List<PrimitiveVerificationStatus>> verifications = new(StringComparer.Ordinal);
        foreach (AnalysisStage declared in scenario.Stages.Where(s => s.Kind is "tlc" or "trace"))
            if (run.Assumptions.Where(a => a.Stage == declared.Id).ToList() is { Count: > 1 } ||
                Schema.Hash(run.Assumptions.FirstOrDefault(a => a.Stage == declared.Id)?.Fairness ?? []) != Schema.Hash(declared.Fairness ?? []))
                Error(ErrorCode.WorkflowStageInconsistent, "Run fairness assumptions differ from the declared fairness of stage " + declared.Id + ".");
        foreach (AnalysisStage declared in scenario.Stages.Where(s => VeilChecks.IsStage(s.Kind)))
        {
            string config = RecordedPath(ProjectInputs.Resolve(path, declared.Config!));
            VeilAnalysis analysis = ProjectInputs.Read<VeilAnalysis>(config);
            List<FairnessAssumption> expected = analysis.Fairness == null ? [] :
                [new(Assumption: analysis.Fairness)];
            if (run.Assumptions.Where(a => a.Stage == declared.Id).ToList() is { Count: > 1 } ||
                Schema.Hash(run.Assumptions.FirstOrDefault(a => a.Stage == declared.Id)?.Fairness ?? []) != Schema.Hash(expected))
                Error(ErrorCode.WorkflowStageInconsistent, "Run Veil fairness differs from the archived analysis of stage " + declared.Id + ".");
        }
        List<PrimitiveVerificationStatus> Verified(SelectedPrimitive primitive)
        {
            string inspection = primitive.Primitive.Verification.Inspection;
            if (!verifications.TryGetValue(inspection, out List<PrimitiveVerificationStatus>? known))
                verifications.Add(inspection, known = ReviewStatus(path, project, inspection) == "accepted"
                    ? Verification(path, project, policy, inspection, supporting) : []);
            return known;
        }
        AcceptanceWorklist worklist = new(run, scenario, policy.Requirements.Where(r => r.Scenario == run.Scenario).ToList(), issues, groupedDiagnostics);
        List<CheckCoverage> coverage = ProjectInputs.Coverage(project, policy, [run.Scenario]);
        foreach (CheckCoverage obligation in coverage)
            foreach (string gap in obligation.Gaps)
                Error(ErrorCode.WorkflowPrerequisiteMissing, obligation.Id + ": " + gap);
        if (run.ExecutionStatus != "completed") Error(ErrorCode.WorkflowExecutionIncomplete, "Execution did not complete; a timeout/build failure cannot satisfy a negative control.", worklist.HasIncompleteStages);
        if (run.Stages.Select(s => s.Id).Distinct().Count() != run.Stages.Count ||
            !run.Stages.Select(s => s.Id).Order().SequenceEqual(scenario.Stages.Select(s => s.Id).Order()))
            Error(ErrorCode.WorkflowExecutionIncomplete, "The run does not contain exactly the declared stages.");
        if (run.Fingerprints.Count == 0 || run.Artifacts.Count == 0) Error(ErrorCode.WorkflowProvenanceInconsistent, "Missing run provenance.");
        if (run.Fingerprints.ContainsKey("tool:tlalink-sha256"))
            foreach (AnalysisStage stage in scenario.Stages)
                if (run.Fingerprints.GetValueOrDefault(ExecutionSemantics.Key(stage.Kind)) !=
                    ExecutionSemantics.Version(stage.Kind))
                    Error(ErrorCode.WorkflowEvidenceStale,
                        "Run execution semantics differ for " + stage.Kind + "; collect fresh evidence.");
        foreach (var pin in run.Fingerprints.Where(p => FilePaths.IsAbsolute(p.Key)))
        {
            string archived = SafePath(directory, Path.Combine("inputs", pin.Value));
            if (!File.Exists(archived) || Files.Hash(archived) != pin.Value)
                Error(ErrorCode.WorkflowProvenanceInconsistent, "Missing/changed archived input: " + pin.Key);
        }
        foreach (var artifact in run.Artifacts)
        {
            string file = SafePath(directory, artifact.Key);
            if (!File.Exists(file) || Files.Hash(file) != artifact.Value)
                Error(ErrorCode.WorkflowProvenanceInconsistent, "Missing/changed run artifact: " + artifact.Key);
        }
        Dictionary<string, IAnalysisResult> evidence = new(StringComparer.Ordinal);
        foreach (WorkflowStageResult stage in run.Stages)
        {
            AnalysisStage? selectedStage = scenario.Stages.SingleOrDefault(s => s.Id == stage.Id);
            if (selectedStage == null)
            {
                Error(ErrorCode.WorkflowStageInconsistent, "Run contains an undeclared stage: " + stage.Id);
                continue;
            }
            if (stage.ExecutionStatus != "completed" || string.IsNullOrEmpty(stage.Evidence))
            {
                Error(ErrorCode.WorkflowExecutionIncomplete, "Stage incomplete or blocked: " + stage.Id, true);
                continue;
            }
            string file = SafePath(directory, stage.Evidence);
            if (stage.Evidence != Path.Combine(stage.Id, "result.json") ||
                !run.Artifacts.TryGetValue(stage.Evidence, out string? hash) || hash != stage.Sha256 ||
                !File.Exists(file) || Files.Hash(file) != hash)
            {
                Error(ErrorCode.WorkflowProvenanceInconsistent, "Stage evidence is missing or inconsistent: " + stage.Id);
                continue;
            }
            IAnalysisResult result = AnalysisDocuments.Read(file);
            if (result.SchemaVersion != Schema.Version ||
                ProjectWorkflow.Outcome(stage.Kind, result) != stage.Outcome ||
                selectedStage.Kind != stage.Kind || !AnalysisDocuments.MatchesStage(stage.Kind, result))
            {
                Error(ErrorCode.WorkflowStageInconsistent, "Stage outcome/schema/kind contradicts its evidence: " + stage.Id);
                continue;
            }
            if (result is IntegratedResult integrated)
                issues.AddRange(IntegratedEvidence.Validate(integrated, Path.Combine(directory, "inputs")));
            if (stage.Kind is "tlc" or "trace")
            {
                AnalysisStage evidenceStage = selectedStage;
                if (result is TlcResult tlc)
                    issues.AddRange(TlcResultStore.ValidateRunStage(path, project, selectedStage, stage,
                        Path.Combine(directory, stage.Id), tlc, run.Fingerprints, out evidenceStage));
                issues.AddRange(TlcResources.ValidateEvidence(result, evidenceStage, Path.Combine(directory, stage.Id)));
                if (stage.RequestedResources != evidenceStage.Resources || stage.Resources != TlcResources.Effective(stage.Kind, evidenceStage.Resources))
                    Error(ErrorCode.WorkflowStageInconsistent, "Run-stage resource summary differs from its declaration.");
            }
            if (stage.Kind != "tlc" && stage.StoredResults != null)
                Error(ErrorCode.WorkflowStageInconsistent, "Only tlc stages can carry stored results: " + stage.Id);
            if (result is CSharpRegressionResult or DafnyResult or VeilResult or VeilTraceResult or RustTraceResult or RustSourceResult or LeanCilResult)
            {
                string engine = Path.Combine(directory, stage.Id, "engine");
                IArtifactEvidence artifact = (IArtifactEvidence)result;
                List<Issue> snapshot = StageEvidence.Validate(artifact, engine, false);
                issues.AddRange(snapshot);
                if (snapshot.Count == 0)
                    issues.AddRange(result is CSharpRegressionResult regression ? CSharpRegression.Validate(regression, engine, true) :
                        result is VeilResult veil ? VeilBackend.Validate(veil, engine, true) :
                        result is VeilTraceResult veilTrace ? VeilTraceBackend.Validate(veilTrace, engine, true) :
                        result is RustTraceResult rustTrace ? RustTrace.Validate(rustTrace, engine, true) :
                        result is RustSourceResult rustSource ? RustSource.Validate(rustSource, engine, true) :
                        result is LeanCilResult leanCil ? LeanCilArchiveReader.Validate(leanCil, engine, true) :
                        DafnyAnalysisBackend.Validate((DafnyResult)result, engine));
                (int timeout, string configHash, string config) = result switch {
                    CSharpRegressionResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    DafnyResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    VeilResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    VeilTraceResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    RustTraceResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    RustSourceResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    LeanCilResult r => (r.TimeoutSeconds, r.ConfigSha256, r.Config),
                    _ => throw new InvalidOperationException("Unsupported native stage.")
                };
                if (timeout != selectedStage.TimeoutSeconds ||
                    configHash != Files.Hash(ProjectInputs.Resolve(path, selectedStage.Config!)) ||
                    !FilePaths.Comparer.Equals(config, ProjectInputs.Resolve(path, selectedStage.Config!)) ||
                    result is DafnyResult dafny && !FilePaths.Comparer.Equals(dafny.Dafny,
                        ProjectInputs.Resolve(path, project.Tools.Dafny!.Path)))
                    Error(ErrorCode.WorkflowStageInconsistent, "Native regression/Dafny evidence differs from the declared config/tool/deadline.");
                if (result is RustTraceResult { Validation: { } validation } rust)
                {
                    ExecutionReceipt receipt = ProjectInputs.Read<ExecutionReceipt>(Path.Combine(engine, "execution", "execution.json"));
                    string[] arguments = validation.Invocation.Arguments;
                    int classPath = Array.IndexOf(arguments, "-cp");
                    if (!receipt.RunArguments.Skip(2).SequenceEqual(selectedStage.Arguments ?? []) ||
                        classPath < 0 || classPath + 1 >= arguments.Length ||
                        rust.Fingerprints.GetValueOrDefault(ProjectInputs.Resolve(path, project.Tools.Jar!.Path)) !=
                            project.Tools.Jar.Sha256.ToLowerInvariant() ||
                        !File.Exists(arguments[classPath + 1]) ||
                        Files.Hash(arguments[classPath + 1]) != project.Tools.Jar.Sha256.ToLowerInvariant())
                        Error(ErrorCode.WorkflowStageInconsistent, "Rust harness arguments or TLC tool differ from the declared stage.");
                }
            }
            if (result is SynchronizationResult synchronization &&
                (!FilePaths.Comparer.Equals(synchronization.Region.Scope, RecordedPath(ProjectInputs.Resolve(path, selectedStage.Scope!))) ||
                    synchronization.Status != synchronization.Region.Status ||
                    !synchronization.Diagnostics.SequenceEqual(synchronization.Region.Diagnostics)))
                Error(ErrorCode.WorkflowStageInconsistent, "Synchronization evidence differs from the declared scope or its own region report: " + stage.Id);
            if (result is PPacket p)
            {
                issues.AddRange(PEvidence.Validate(p, Path.Combine(directory, stage.Id, "engine")));
                if (p.TimeoutSeconds != selectedStage.TimeoutSeconds)
                    Error(ErrorCode.WorkflowStageInconsistent, "P stage deadline differs from the declared stage.");
            }
            if (result is ApalachePacket apalache)
            {
                issues.AddRange(ApalacheEvidence.Validate(apalache, Path.Combine(directory, stage.Id, "engine")));
                ApalacheAnalysis analysis = ApalacheInputs.Load(ProjectInputs.Resolve(path, selectedStage.Config!), new(FilePaths.Comparer));
                if (apalache.TimeoutSeconds != selectedStage.TimeoutSeconds ||
                    apalache.Mode != analysis.Mode ||
                    apalache.ConfigSha256 != Files.Hash(ProjectInputs.Resolve(path, selectedStage.Config!)) ||
                    !FilePaths.Comparer.Equals(apalache.Jar, ProjectInputs.Resolve(path, project.Tools.Apalache!.Path)))
                    Error(ErrorCode.WorkflowStageInconsistent, "Apalache evidence differs from the declared stage/configuration/tool/deadline.");
            }
            evidence[stage.Id] = result;
        }
        HashSet<string> reviewOnly = issues.Count == 0
            ? WorkflowInputRoles.ReviewOnly(path, project, policy, run, directory, evidence, selectedPrimitives,
                comparison.ReviewInputs)
            : new(FilePaths.Comparer);
        List<string> changedReviewInputs = [];
        foreach (var pin in run.Fingerprints.Where(p => FilePaths.IsAbsolute(p.Key)))
        {
            if (!FilePaths.IsNativeAbsolute(pin.Key))
            {
                Error(ErrorCode.WorkflowEvidenceStale, "Input uses a foreign filesystem root: " + pin.Key);
                continue;
            }
            string current = WorkflowInputRoles.CurrentInput(path, run, pin.Key);
            bool toolProvenance = Path.GetFileName(pin.Key).Equals("TlaLink.dll", StringComparison.OrdinalIgnoreCase) &&
                run.Fingerprints.GetValueOrDefault("tool:tlalink-sha256") == pin.Value;
            if (!File.Exists(current) || Files.Hash(current) != pin.Value)
            {
                if (toolProvenance) continue;
                if (reviewOnly.Contains(current)) changedReviewInputs.Add(current);
                else Error(ErrorCode.WorkflowEvidenceStale, "Stale current input: " + current);
            }
        }
        foreach (var pin in project.Authoring!.Fingerprints)
            if (!File.Exists(pin.Key) || Files.Hash(pin.Key) != pin.Value)
                Error(ErrorCode.WorkflowEvidenceStale, "Current project authoring changed during reassessment: " + pin.Key);
        string currentPolicy = ProjectInputs.Resolve(path, project.Requirements);
        if (comparison.Report.Current.RequirementsSha256 is string currentPolicyHash &&
            (!File.Exists(currentPolicy) || Files.Hash(currentPolicy) != currentPolicyHash))
            Error(ErrorCode.WorkflowEvidenceStale, "Current acceptance policy changed during reassessment: " + currentPolicy);
        List<RequirementResult> requirements = [];
        foreach (AnalysisRequirement requirement in policy.Requirements.Where(r => r.Scenario == run.Scenario))
        {
            List<string> missing = [];
            List<string> actionable = [];
            void Missing(string reason, bool grouped = false)
            {
                missing.Add(reason);
                if (!grouped) actionable.Add(reason);
            }
            WorkflowStageResult? stage = run.Stages.FirstOrDefault(s => s.Id == requirement.Stage);
            AnalysisStage selected = scenario.Stages.Single(s => s.Id == requirement.Stage);
            if (selected.Config != null)
            {
                // The run records raw hashes; a policy with normalized_line_hashing rehashes the archived config bytes.
                string recordedConfig = FilePaths.Full(selected.Config, run.ProjectDirectory);
                string? configHash = null;
                if (recordedPaths.TryGetValue(recordedConfig, out string? hash))
                {
                    string archivedConfig = SafePath(directory, Path.Combine("inputs", hash));
                    configHash = !policy.NormalizedLineHashing ? hash
                        : File.Exists(archivedConfig) ? Files.HashTextFile(archivedConfig, normalizedLineHashing: true) : null;
                }
                if (configHash == null || !configHash.Equals(requirement.ConfigSha256, StringComparison.OrdinalIgnoreCase))
                    Missing("independently approved configuration bounds/properties");
            }
            if (stage == null || stage.ExecutionStatus != "completed" || stage.Outcome != requirement.Expected)
                Missing("expected completed outcome " + requirement.Expected, worklist.IsIncomplete(requirement.Stage));
            if (!evidence.TryGetValue(requirement.Stage, out IAnalysisResult? result))
                Missing("validated stage evidence", worklist.IsIncomplete(requirement.Stage));
            else
            {
                string? claim = result switch {
                    PPacket p => p.Claim, ApalachePacket a => a.Claim,
                    CSharpRegressionResult r => r.Claim, DafnyResult d => d.Claim, VeilResult v => v.Claim,
                    VeilTraceResult v => v.Claim, LeanVerificationResult lean => lean.Claim, LeanCilResult leanCil => leanCil.Claim, _ => null
                };
                if ((PInputs.IsStage(selected.Kind) || ApalacheInputs.IsStage(selected.Kind) || VeilChecks.IsStage(selected.Kind) ||
                    selected.Kind is "veil-trace" or "csharp-regression" or "dafny-verify" or "leancil-verify") &&
                    claim != requirement.Claim)
                    Missing("evidence claim " + requirement.Claim);
                List<string> diagnostics = result.Diagnostics.Select(d => d.Code).ToList();
                if (requirement.Diagnostic != null && !diagnostics.Contains(requirement.Diagnostic))
                    Missing("diagnostic " + requirement.Diagnostic);
                if (requirement.DiagnosticText != null &&
                    !result.Diagnostics.Any(d => d.Code == requirement.Diagnostic &&
                        d.Message.Contains(requirement.DiagnosticText, StringComparison.Ordinal)))
                    Missing("diagnostic " + requirement.Diagnostic + " containing literal text " + requirement.DiagnosticText);
                if (requirement.DiagnosticCount is int count &&
                    result.Diagnostics.Count(d => d.Code == requirement.Diagnostic &&
                        (requirement.DiagnosticText == null || d.Message.Contains(requirement.DiagnosticText, StringComparison.Ordinal))) != count)
                    Missing("exactly " + count + " matching rejection diagnostics");
                if (requirement.FingerprintFunctions is int required && stage != null && result is TlcResult tlc &&
                    TlcResultStore.PassedFingerprints(stage, tlc).Count is int passes && passes < required)
                    Missing("passes under " + required + " distinct fingerprint functions (found " + passes + ")");
                HashSet<string> tested = [];
                HashSet<string> cases = [];
                if (result is PPacket pEvidence)
                    foreach (PSourceLink link in pEvidence.Links) tested.Add(link.Id);
                if (result is VeilTraceResult veilTrace)
                    tested.UnionWith(veilTrace.ObservedBindings);
                if (result is IntegratedResult { Execution: { } execution })
                {
                    tested.UnionWith(execution.TestedBindings);
                    foreach (CaseComparison item in execution.Cases) cases.Add(item.Binding + "/" + item.Id);
                }
                foreach (string binding in requirement.Bindings ?? [])
                    if (!tested.Contains(binding)) Missing("tested binding " + binding);
                foreach (string id in requirement.Cases ?? [])
                    if (!cases.Contains(id)) Missing("case " + id);
                if (requirement.Tests != null)
                {
                    List<string> ids = result is CSharpRegressionResult regression
                        ? regression.Tests.Select(t => t.Id).ToList() : [];
                    if (!ids.Order(StringComparer.Ordinal).SequenceEqual(requirement.Tests.Order(StringComparer.Ordinal)))
                        Missing("exact selected test IDs");
                }
            }
            List<SelectedPrimitive> requiredPrimitives = Primitives.Required(path, project, run.Scenario, [selected]);
            foreach (string review in (requirement.Reviews ?? []).Concat(requiredPrimitives.Select(p => p.Primitive.Verification.Inspection))
                .Distinct(StringComparer.Ordinal))
            {
                string status = ReviewStatus(path, project, review);
                if (status != "accepted")
                {
                    Missing("current accepted review " + review, true);
                    worklist.Review(review, status, requirement);
                }
            }
            foreach (SelectedPrimitive primitive in requiredPrimitives)
                foreach (PrimitiveVerificationStatus verification in Verified(primitive).Where(v => v.Status != "accepted"))
                    Missing("accepted verification scenario " + verification.Scenario + " for primitive " + primitive.Primitive.Id +
                        " (" + verification.Status + ")");
            worklist.Requirement(requirement, actionable);
            if (missing.Count > 0) Error(ErrorCode.WorkflowRequirementUnsatisfied, requirement.Id + ": missing " + string.Join(", ", missing), true);
            requirements.Add(new RequirementResult(requirement.Id, missing.Count == 0 ? "satisfied" : "unsatisfied", missing));
        }
        if (requirements.Count == 0) Error(ErrorCode.WorkflowRequirementUnsatisfied, "No requirements for this scenario.");
        bool accepted = issues.All(i => i.Severity != "error");
        Dictionary<string, string> supportStatus = new(StringComparer.Ordinal);
        string Support(SelectedPrimitive primitive)
        {
            if (supportStatus.TryGetValue(primitive.Primitive.Id, out string? known)) return known;
            bool current = ReviewStatus(path, project, primitive.Primitive.Verification.Inspection) == "accepted" &&
                Verified(primitive).All(v => v.Status == "accepted") &&
                (primitive.Primitive.DependsOn ?? []).All(id => Support(selectedPrimitives.Single(p => p.Primitive.Id == id)) == "current");
            supportStatus.Add(primitive.Primitive.Id, current ? "current" : "not-current");
            return supportStatus[primitive.Primitive.Id];
        }
        List<string> requiredInspections = Primitives.Inspections(path, project, run.Scenario, scenario.Stages).ToList();
        AcceptanceResult report = new(Schema.Version, "acceptance-result", project.Id, run.Scenario,
            directory, Files.Hash(runPath), run.ExecutionStatus,
            issues.Any(i => i.Code == ErrorCode.WorkflowProvenanceInconsistent.Id()) ? "inconsistent" : "consistent",
            issues.Any(i => i.Is(ErrorCode.WorkflowProjectChanged, ErrorCode.WorkflowEvidenceStale)) ? "stale" : "current",
            accepted ? "accepted" : "not-accepted", requirements, issues, coverage,
            selectedPrimitives.Select(p => {
                bool verifiedHere = p.Primitive.Verification.Scenarios.Contains(run.Scenario, StringComparer.Ordinal);
                return new AcceptancePrimitive(p.Scope, p.Primitive.Id, p.Primitive.PrimitiveKind, p.Primitive.Type,
                    verifiedHere ? "verified-by-this-scenario" : "required",
                    p.Primitive.Verification.Inspection, ReviewStatus(path, project, p.Primitive.Verification.Inspection),
                    verifiedHere ? [] : Verified(p), verifiedHere ? "established-by-this-scenario" : Support(p),
                    p.Primitive.DependsOn ?? [], RecordedGuarantees(p),
                    RecordedGuarantees(p).Where(g => g.Status != "discharged").Select(g => g.Guarantee).ToList(),
                    p.Primitive.Assumptions, p.Primitive.Limits,
                    "Caller results are conditional on this primitive's verification scenarios and inspection; guarantees are discharged only by their recorded static checks and the others are outstanding obligations; not machine-checked C# refinement.");
            }).ToList(),
            policy.Requirements.Where(r => r.Scenario == run.Scenario).SelectMany(r => r.Reviews ?? [])
                .Concat(requiredInspections)
                .Distinct().Select(id => {
                    ReviewObligation obligation = project.Obligations.Single(o => o.Id == id);
                    return new ReviewResult(id, ReviewStatus(path, project, id),
                        LatestReview(path, project, id), obligation.Claim, obligation.Decision);
                }).ToList(),
            issues.Select(i => i.Message).Distinct().ToList(),
            "Acceptance of declared bounded evidence and explicit reviews, not general C# refinement or host authentication.")
            { ChangedReviewInputs = changedReviewInputs, PolicyReassessment = comparison.Report, Assumptions = run.Assumptions };
        report = report with { NextSteps = WorkflowRerunGuidance.Create(path, project, scenario, run, report) };
        return (report,
            accepted ? 0 : issues.Any(i => i.Is(ErrorCode.WorkflowProjectChanged, ErrorCode.WorkflowExecutionIncomplete, ErrorCode.WorkflowEvidenceStale)) ? 2 : 1,
            worklist);
    }

    public static string ReviewStatus(string path, AnalysisProject project, string id)
    {
        ReviewObligation obligation = project.Obligations.Single(o => o.Id == id);
        ReviewDecision? review = LatestReview(path, project, id);
        if (review == null) return "pending";
        if (review.ObligationSha256 != Schema.Hash(obligation)) return "stale";
        if (review.Origin != obligation.Origin) return "origin-mismatch";
        List<string> required = obligation.Inputs.Concat(review.Evidence).Concat(review.PrimitiveSupport?.Inputs ?? [])
            .Select(p => ProjectInputs.Resolve(path, p))
            .Distinct(FilePaths.Comparer).ToList();
        Dictionary<string, string> fingerprints = new(FilePaths.Comparer);
        foreach (var pin in review.Fingerprints)
            if (!fingerprints.TryAdd(ProjectInputs.Resolve(path, pin.Key), pin.Value))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Review fingerprints contain aliased input paths.");
        if (fingerprints.Count != required.Count) return "stale";
        foreach (string input in required)
            if (!fingerprints.TryGetValue(input, out string? hash) || !File.Exists(input) ||
                Files.HashTextFile(input, Files.ReviewNormalizesLines(input, review.NormalizedLineHashing)) != hash)
                return "stale";
        Dictionary<string, string> supportPins = new(FilePaths.Comparer);
        CurrentPrimitiveSupport? currentSupport = Primitives.Support(path, project, id, supportPins, validate: false,
            review.NormalizedLineHashing);
        PrimitiveSupport? recorded = review.PrimitiveSupport;
        if (currentSupport != null && (recorded == null ||
            currentSupport.SelectionSha256 != recorded.SelectionSha256 ||
            currentSupport.SourceContextSha256 != recorded.SourceContextSha256 ||
            currentSupport.Inputs.Any(p => !recorded.Inputs
                .Select(i => ProjectInputs.Resolve(path, i)).Contains(ProjectInputs.Resolve(path, p), FilePaths.Comparer)) ||
            review.Disposition == "accepted" && (
                !recorded.Verification.Select(v => v.Scenario).Order(StringComparer.Ordinal).SequenceEqual(currentSupport.Scenarios) ||
                recorded.Verification.Any(v => !review.Evidence.Contains(v.Receipt, FilePaths.Comparer)))) ||
            currentSupport == null && recorded != null)
            return "stale";
        return review.Disposition;
    }

    /// <summary>Re-evaluates the acceptance receipts recorded with a primitive inspection; nothing is cached.</summary>
    internal static List<PrimitiveVerificationStatus> Verification(string path, AnalysisProject project, AcceptancePolicy policy,
        string inspection, HashSet<string> supporting)
    {
        List<PrimitiveVerificationStatus> result = [];
        foreach (PrimitiveVerificationEvidence item in LatestReview(path, project, inspection)?.PrimitiveSupport?.Verification ?? [])
        {
            string status;
            if (!supporting.Add(inspection)) status = "cyclic";
            else
            {
                try
                {
                    AcceptanceResult receipt = ProjectInputs.Read<AcceptanceResult>(ProjectInputs.Resolve(path, item.Receipt));
                    AcceptanceResult current = Evaluate(path, project, policy, receipt.Run, supporting).Report;
                    status = receipt.Scenario != item.Scenario || current.Scenario != item.Scenario ||
                        current.RunSha256 != receipt.RunSha256 ? "inconsistent" : current.AcceptanceStatus;
                }
                catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or JsonException)
                {
                    status = "unavailable";
                }
                finally { supporting.Remove(inspection); }
            }
            result.Add(new(item.Scenario, item.Receipt, status));
        }
        return result;
    }

    public static int RecordReview(string path, AnalysisProject project, AcceptancePolicy policy, CliOptions options)
    {
        string id = options.Required("obligation");
        ReviewObligation obligation = project.Obligations.SingleOrDefault(o => o.Id == id)
            ?? throw new InputException(ErrorCode.InvalidWorkflowInput, "Unknown obligation: " + id);
        string reviewer = options.Required("reviewer"), rationale = options.Required("rationale");
        string disposition = options.Get("disposition", "accepted");
        string defaultOrigin = obligation.Origin == ReviewOrigin.Agent ? "agent" : "human";
        ReviewOrigin origin = options.Get("origin", defaultOrigin) switch {
            "human" => ReviewOrigin.Human, "agent" => ReviewOrigin.Agent,
            _ => throw new InputException(ErrorCode.InvalidWorkflowInput, "Review origin must be human or agent.")
        };
        if (origin != obligation.Origin)
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Review origin must match the obligation; agent inspection cannot satisfy human review.");
        string? selection = options.Optional("selection");
        if (obligation.Decision == null && selection != null ||
            obligation.Decision != null && disposition == "accepted" &&
                (selection == null || !obligation.Decision.Options.Any(option => option.Id == selection)) ||
            disposition != "accepted" && selection != null)
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                obligation.Decision == null
                    ? "Only a human decision obligation accepts --selection."
                    : "An accepted human decision requires one declared --selection; pending or rejected reviews cannot select an option.");
        List<string> evidence = options.Many("evidence");
        if (string.IsNullOrWhiteSpace(reviewer) || string.IsNullOrWhiteSpace(rationale) ||
            disposition is not ("accepted" or "rejected" or "pending") || evidence.Count == 0)
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Record an explicit reviewer, rationale, disposition and supporting evidence paths relative to the project.");
        string directory = Path.GetDirectoryName(path)!;
        evidence = evidence.Select(p => FilePaths.Relative(p, directory)).Distinct(FilePaths.Comparer).ToList();
        Dictionary<string, string> fingerprints = new(FilePaths.Comparer);
        const bool normalized = true;
        foreach (string input in obligation.Inputs.Concat(evidence).Select(p => FilePaths.Relative(p, directory)).Distinct(FilePaths.Comparer))
        {
            string resolved = ProjectInputs.Resolve(path, input);
            fingerprints.Add(input, Files.HashTextFile(resolved, Files.ReviewNormalizesLines(resolved, normalized)));
        }
        Dictionary<string, string> supportPins = new(FilePaths.Comparer);
        CurrentPrimitiveSupport? current = Primitives.Support(path, project, id, supportPins, validate: true, normalized);
        List<PrimitiveVerificationEvidence> verification = [];
        if (current != null && disposition == "accepted")
            foreach (string scenario in current.Scenarios)
            {
                List<(string Path, AcceptanceResult Receipt)> receipts = evidence.Select(p => (Path: p, Receipt: Receipt(ProjectInputs.Resolve(path, p))))
                    .Where(r => r.Receipt?.Scenario == scenario).Select(r => (r.Path, r.Receipt!)).ToList();
                if (receipts.Count != 1)
                    throw new InputException(ErrorCode.InvalidWorkflowInput,
                        "Accepted primitive inspection needs exactly one acceptance receipt as evidence for verification scenario " + scenario + ".");
                AcceptanceResult receipt = receipts[0].Receipt;
                HashSet<string> supporting = new(StringComparer.Ordinal) { id };
                AcceptanceResult evaluation = Evaluate(path, project, policy, receipt.Run, supporting).Report;
                if (receipt.Project != project.Id || receipt.AcceptanceStatus != "accepted" ||
                    evaluation.AcceptanceStatus != "accepted" || evaluation.RunSha256 != receipt.RunSha256)
                    throw new InputException(ErrorCode.InvalidWorkflowInput,
                        "Verification scenario " + scenario + " is not currently accepted for the recorded run: " + receipt.Run);
                verification.Add(new(scenario, receipts[0].Path));
            }
        foreach (var pin in supportPins)
        {
            string key = fingerprints.Keys.SingleOrDefault(k =>
                FilePaths.Comparer.Equals(ProjectInputs.Resolve(path, k), ProjectInputs.Resolve(path, pin.Key))) ?? pin.Key;
            string resolved = ProjectInputs.Resolve(path, pin.Key);
            Files.Pin(fingerprints, key, Files.HashTextFile(resolved, Files.ReviewNormalizesLines(resolved, normalized), pin.Value));
        }
        PrimitiveSupport? support = current == null ? null : new(current.SelectionSha256, current.SourceContextSha256,
            current.Inputs.Select(p => fingerprints.Keys.Single(k =>
                FilePaths.Comparer.Equals(ProjectInputs.Resolve(path, k), ProjectInputs.Resolve(path, p)))).ToList(), verification);
        ReviewDecision review = new(Schema.Version, "review-decision", id, Schema.Hash(obligation), disposition, reviewer,
            rationale, DateTimeOffset.UtcNow, fingerprints, evidence, origin, support, selection, normalized);
        directory = Path.Combine(ProjectInputs.Resolve(path, project.ReviewDirectory), id);
        Directory.CreateDirectory(directory);
        string output = Path.Combine(directory, DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffffff") + "-" + Guid.NewGuid().ToString("N") + ".json");
        Files.WriteNew(output, review);
        ProjectWorkflow.Render(new RecordedReview(Schema.Version, "recorded-review", output, review,
            "An explicit review assertion, not authenticated reviewer identity or a machine proof."), options);
        return 0;
    }

    private static ReviewDecision? LatestReview(string path, AnalysisProject project, string id)
    {
        string directory = Path.Combine(ProjectInputs.Resolve(path, project.ReviewDirectory), id);
        if (!Directory.Exists(directory)) return null;
        List<ReviewDecision> decisions = [];
        foreach (string file in Directory.EnumerateFiles(directory, "*.json"))
        {
            ReviewDecision review = ProjectInputs.Read<ReviewDecision>(file);
            if (review.SchemaVersion != Schema.Version || review.Kind != "review-decision" || review.Obligation != id ||
                !Enum.IsDefined(review.Origin) ||
                review.Disposition is not ("accepted" or "rejected" or "pending") || review.Fingerprints.Count == 0 ||
                review.Evidence.Count == 0 || string.IsNullOrWhiteSpace(review.Reviewer) || string.IsNullOrWhiteSpace(review.Rationale))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid review decision: " + file);
            if (review.Origin == ReviewOrigin.Agent && review.Selection != null ||
                review.Origin == ReviewOrigin.Human && review.Disposition == "accepted" &&
                    string.IsNullOrWhiteSpace(review.Selection) ||
                review.Disposition != "accepted" && review.Selection != null)
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid human decision selection: " + file);
            if (review.PrimitiveSupport is { } support && (support.Inputs.Count == 0 ||
                support.Inputs.Distinct(FilePaths.Comparer).Count() != support.Inputs.Count ||
                support.Verification.Any(v => v == null || !Schema.IsStableId(v.Scenario) || !review.Evidence.Contains(v.Receipt, FilePaths.Comparer)) ||
                support.Verification.Select(v => v.Scenario).Distinct(StringComparer.Ordinal).Count() != support.Verification.Count ||
                new[] { support.SelectionSha256, support.SourceContextSha256 }.Any(h => h.Length != 64 || h.Any(c => !char.IsAsciiHexDigit(c)))))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid primitive support in review: " + file);
            decisions.Add(review);
        }
        return decisions.OrderByDescending(r => r.RecordedAt).FirstOrDefault();
    }

    private static AcceptanceResult? Receipt(string file)
    {
        if (!Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return null;
        try
        {
            JsonElement root = JsonSerializer.Deserialize<JsonElement>(Files.Read(file), ProjectInputs.Json);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out JsonElement kind) ||
                kind.ValueKind != JsonValueKind.String || kind.GetString() != "acceptance-result")
                return null;
            Files.RequireSchema(root, "acceptance-result");
            return root.Deserialize<AcceptanceResult>(ProjectInputs.Json);
        }
        catch (JsonException) { return null; }
    }

    internal static string SafePath(string root, string relative)
    {
        string path = FilePaths.Full(relative, root);
        if (FilePaths.IsAbsolute(relative) || !path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            FilePaths.Comparison))
            throw new InputException(ErrorCode.WorkflowProvenanceInconsistent, "Artifact paths must remain inside the run directory.");
        return path;
    }

}
