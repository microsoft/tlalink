namespace TlaLink;

public static class ProjectReport
{
    public static int Run(CliOptions options)
    {
        if (options.Has("manifest") || !options.Has("project") || options.Many("run").Count is < 1 or > 100)
            throw new InputException(ErrorCode.InvalidReportInput, "Choose --manifest, or --project with 1..100 explicit --run directories.");
        string path = FilePaths.Full(options.Required("project")), output = FilePaths.Full(options.Required("output"));
        string manifestPath = output + ".json";
        List<string> runs = options.Many("run").Select(p => FilePaths.Full(p)).ToList();
        if (runs.Distinct(FilePaths.Comparer).Count() != runs.Count)
            throw new InputException(ErrorCode.InvalidReportInput, "Report runs must be distinct explicit directories; there is no automatic latest-run selection.");
        List<string> evaluations = runs.Select((_, i) => output + ".run-" + (i + 1) + ".acceptance.json").ToList();
        foreach (string file in evaluations.Append(output).Append(manifestPath))
            if (File.Exists(file) || Directory.Exists(file))
                throw new InputException(ErrorCode.InvalidReportInput, "Report outputs must be new: " + file);
        var (project, policy) = ProjectInputs.Load(path);
        Dictionary<string, string?> snapshot = new(FilePaths.Comparer);
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        void Observe(string file)
        {
            if (!snapshot.ContainsKey(file)) snapshot.Add(file, File.Exists(file) ? Files.Hash(file) : null);
        }
        // A generated manifest copies a source report's fingerprints, so it keeps that report's
        // normalized_line_hashing; otherwise it uses normalized line hashing.
        bool normalized = true;
        void Pin(string file)
        {
            Observe(file);
            if (snapshot[file] is string hash) Files.Pin(pins, file, Files.HashTextFile(file, normalized, hash));
        }
        EvidenceReportManifest? sourceReport = null;
        if (options.Has("source-inventory") && !options.Has("source-report"))
            throw new InputException(ErrorCode.InvalidReportInput, "--source-inventory requires an explicit --source-report policy.");
        string? sourcePath = options.Optional("source-report") is string sourceOption ? FilePaths.Full(sourceOption) : null;
        if (sourcePath != null)
        {
            Observe(sourcePath);
            sourceReport = EvidenceReport.Rebase(ProjectInputs.Read<EvidenceReportManifest>(sourcePath), Path.GetDirectoryName(sourcePath)!);
            normalized = sourceReport.NormalizedLineHashing;
        }
        Pin(path);
        Pin(ProjectInputs.Resolve(path, project.Requirements));
        if (sourcePath != null && sourceReport != null)
        {
            Pin(sourcePath);
            if (options.Optional("source-inventory") is string inventoryPath)
            {
                if (sourceReport.SourceInventories is not { Count: 1 } ||
                    sourceReport.SourceInventories[0].Inventory != null)
                    throw new InputException(ErrorCode.InvalidReportInput,
                        "--source-inventory binds exactly one null inventory slot; it cannot replace a declared inventory.");
                inventoryPath = FilePaths.Full(inventoryPath);
                sourceReport.SourceInventories[0] = sourceReport.SourceInventories[0] with { Inventory = inventoryPath };
                Observe(inventoryPath);
                Files.Pin(sourceReport.Fingerprints, inventoryPath, Files.HashTextFile(inventoryPath, normalized));
            }
            foreach (var pin in sourceReport.Fingerprints)
            {
                Observe(pin.Key);
                Files.Pin(pins, pin.Key, pin.Value);
            }
        }
        List<EvidenceReportNode> nodes = [];
        List<(string File, AcceptanceResult Report)> pending = [];
        List<string> gaps = ["Source dispositions and source/model correspondence are not inferred from project stages. No code inventory is manufactured."];
        for (int i = 0; i < runs.Count; i++)
        {
            string runPath = Path.Combine(runs[i], "run.json"), prefix = "run-" + (i + 1);
            Pin(runPath);
            WorkflowRun run = ProjectInputs.Read<WorkflowRun>(runPath);
            foreach (var artifact in run.Artifacts) Pin(ProjectAcceptance.SafePath(runs[i], artifact.Key));
            foreach (var pin in run.Fingerprints.Where(p => FilePaths.IsAbsolute(p.Key)))
            {
                Pin(StageEvidence.Archived(runs[i], pin.Value));
                if (FilePaths.IsNativeAbsolute(pin.Key)) Observe(pin.Key);
            }
            AnalysisScenario scenario = project.Scenarios.SingleOrDefault(s => s.Id == run.Scenario)
                ?? throw new InputException(ErrorCode.InvalidReportInput, "Run scenario is not declared by this project.");
            List<AnalysisRequirement> requirements = policy.Requirements.Where(r => r.Scenario == scenario.Id).ToList();
            List<string> reviews = requirements.SelectMany(r => r.Reviews ?? [])
                .Concat(Primitives.Inspections(path, project, scenario.Id, scenario.Stages)).Distinct(StringComparer.Ordinal).ToList();
            foreach (string id in reviews)
                foreach (string file in project.Obligations.Single(o => o.Id == id).Inputs)
                    Observe(ProjectInputs.Resolve(path, file));
            string reviewDirectory = ProjectInputs.Resolve(path, project.ReviewDirectory);
            List<string> reviewFiles = Directory.Exists(reviewDirectory)
                ? Directory.EnumerateFiles(reviewDirectory, "*.json", SearchOption.AllDirectories).Order(FilePaths.Comparer).ToList() : [];
            foreach (string review in reviewFiles)
            {
                Pin(review);
                ReviewDecision decision = ProjectInputs.Read<ReviewDecision>(review);
                foreach (string input in decision.Fingerprints.Keys) Observe(ProjectInputs.Resolve(path, input));
            }
            var evaluation = ProjectAcceptance.Evaluate(path, project, policy, runs[i]);
            foreach (ReviewResult review in evaluation.Report.Reviews)
                if (review.Decision is { } decision)
                    foreach (string input in decision.Fingerprints.Keys)
                        Observe(ProjectInputs.Resolve(path, input));
            List<string> finalReviews = Directory.Exists(reviewDirectory)
                ? Directory.EnumerateFiles(reviewDirectory, "*.json", SearchOption.AllDirectories).Order(FilePaths.Comparer).ToList() : [];
            if (!reviewFiles.SequenceEqual(finalReviews, FilePaths.Comparer))
                throw new InputException(ErrorCode.ReportSnapshotChanged, "Review history changed during project report generation.");
            pending.Add((evaluations[i], evaluation.Report));
            Dictionary<string, string> stageIds = scenario.Stages.Select((s, n) => (s.Id, ReportId: prefix + ".stage-" + (n + 1)))
                .ToDictionary(p => p.Id, p => p.ReportId, StringComparer.Ordinal);
            Dictionary<string, string> reviewIds = reviews.Select((id, n) => (Id: id, ReportId: prefix + ".review-" + (n + 1)))
                .ToDictionary(p => p.Id, p => p.ReportId, StringComparer.Ordinal);
            List<SelectedPrimitive> primitives = Primitives.Select(path, project, scenario.Stages);
            Dictionary<string, string> primitiveIds = primitives.Select((p, n) => (p.Primitive.Id, Node: prefix + ".primitive-" + (n + 1)))
                .ToDictionary(p => p.Id, p => p.Node, StringComparer.Ordinal);
            foreach (SelectedPrimitive primitive in primitives)
            {
                AcceptancePrimitive accepted = evaluation.Report.Primitives.Single(p => p.Id == primitive.Primitive.Id);
                bool verifiedHere = accepted.Use == "verified-by-this-scenario";
                List<string> discharged = accepted.Guarantees.Where(g => g.Status == "discharged").Select(g => g.Guarantee).ToList();
                nodes.Add(new(primitiveIds[primitive.Primitive.Id], "code", primitive.Primitive.Id,
                    "Declared " + primitive.Primitive.PrimitiveKind + " primitive " + primitive.Primitive.Type +
                    "; support is accepted verification scenarios plus current inspection, not machine-checked C# refinement." +
                    (discharged.Count == 0 ? "" : " Statically checked guarantees: " + string.Join(", ", discharged) + "."),
                    accepted.SupportStatus, verifiedHere ? null : "current",
                    (verifiedHere ? [] : new[] { reviewIds[primitive.Primitive.Verification.Inspection] })
                        .Concat((primitive.Primitive.DependsOn ?? []).Select(id => primitiveIds[id])).ToList(),
                    [runPath, evaluations[i]], primitive.Primitive.Assumptions,
                    [.. primitive.Primitive.Limits, .. accepted.Guarantees.Where(g => g.Status != "discharged").Select(g =>
                        g.Status == "failed" ? "Failed guarantee check: " + g.Guarantee + "." :
                            "Outstanding guarantee obligation: " + g.Guarantee + "; " + g.Check + ".")]));
            }
            foreach (AnalysisStage stage in scenario.Stages)
            {
                WorkflowStageResult? recorded = run.Stages.FirstOrDefault(s => s.Id == stage.Id);
                List<string> evidence = [runPath, evaluations[i]];
                if (recorded?.Evidence is { Length: > 0 }) evidence.Add(ProjectAcceptance.SafePath(runs[i], recorded.Evidence));
                List<string> outcomes = requirements.Where(r => r.Stage == stage.Id).Select(r => r.Expected).Distinct().ToList();
                List<AnalysisRequirement> stageRequirements = requirements.Where(r => r.Stage == stage.Id).ToList();
                List<string> stageReviews = stageRequirements.SelectMany(r => r.Reviews ?? [])
                    .Concat(Primitives.Inspections(path, project, scenario.Id, [stage])).Distinct(StringComparer.Ordinal).ToList();
                var environment = EnvironmentAssumptions(stage, recorded, runs[i]);
                if (run.Assumptions.FirstOrDefault(a => a.Stage == stage.Id) is { } modelAssumptions)
                    environment = ([.. environment.Assumptions, .. ModelAssumptions.Lines(modelAssumptions)],
                        [.. environment.Gaps, .. modelAssumptions.Gaps]);
                List<string> incomplete = recorded == null ? ["missing-stage"] :
                    recorded.ExecutionStatus != "completed" || recorded.Outcome == "incomplete"
                        ? [recorded.ExecutionStatus + " / " + recorded.Outcome, .. recorded.Diagnostics] : [];
                nodes.Add(new(stageIds[stage.Id], stage.Kind == "csharp-regression" ? "test" :
                    stage.Kind is "dafny-verify" or "veil-inductive" or "veil-temporal-proof" or "leancil-verify" ? "proof" :
                    stage.Kind is "trace" or "veil-trace" or "rust-trace" ? "trace" : "check",
                    scenario.Id + ": " + stage.Id, stage.Kind == "leancil-verify" ? LeanCilBackend.Boundary :
                        "Recorded " + stage.Kind + " result; scope remains backend-specific.",
                    recorded?.Outcome ?? "incomplete", outcomes.Count == 1 ? outcomes[0] : null,
                    stage.DependsOn.Select(id => stageIds[id]).Concat(Primitives.Select(path, project, [stage])
                        .Select(p => primitiveIds[p.Primitive.Id])).ToList(), evidence, environment.Assumptions, environment.Gaps,
                    new(prefix, scenario.Id, stage.Id, stage.Kind, recorded?.ExecutionStatus ?? "missing",
                        recorded?.DurationSeconds, recorded?.StoredResults?.Any(s => s.Primary && s.Origin == "reused") == true,
                        Metrics(recorded, runs[i], Pin, incomplete),
                        stageRequirements.Select(r => {
                            RequirementResult disposition = evaluation.Report.Requirements.Single(d => d.Id == r.Id);
                            return new ReportCampaignRequirement(r.Id, r.Expected, disposition.Status, disposition.Missing);
                        }).ToList(),
                        stageReviews.Select(id => new ReportCampaignReview(id,
                            evaluation.Report.Reviews.Single(r => r.Obligation == id).Status)).ToList(),
                        incomplete, evaluation.Report.ArchiveStatus, evaluation.Report.CurrentApplicability,
                        evaluation.Report.AcceptanceStatus, evaluation.Report.NextSteps)));
            }
            foreach (string id in reviews)
            {
                ReviewObligation obligation = project.Obligations.Single(o => o.Id == id);
                ReviewResult review = evaluation.Report.Reviews.Single(r => r.Obligation == id);
                nodes.Add(new(reviewIds[id], "review", id, obligation.Claim, review.Status,
                    "accepted", [], [evaluations[i], path], obligation.Assumptions,
                    ["Review origin: " + obligation.Origin.ToString().ToLowerInvariant() + "; an assertion, not an authenticated identity or machine proof."]));
            }
            List<string> requirementIds = [];
            for (int n = 0; n < requirements.Count; n++)
            {
                AnalysisRequirement requirement = requirements[n];
                RequirementResult disposition = evaluation.Report.Requirements.Single(r => r.Id == requirement.Id);
                string id = prefix + ".requirement-" + (n + 1);
                requirementIds.Add(id);
                nodes.Add(new(id, "requirement", requirement.Id,
                    "Requires " + requirement.Expected + (requirement.Claim == null ? "" : " (" + requirement.Claim + ")"),
                    disposition.Status, "satisfied",
                    new[] { stageIds[requirement.Stage] }.Concat((requirement.Reviews ?? [])
                        .Concat(Primitives.Inspections(path, project, scenario.Id, [scenario.Stages.Single(s => s.Id == requirement.Stage)]))
                        .Distinct(StringComparer.Ordinal).Select(r => reviewIds[r])).ToList(),
                    [evaluations[i], ProjectInputs.Resolve(path, project.Requirements)], [],
                    disposition.Missing));
            }
            List<string> missing = evaluation.Report.Diagnostics.Select(d => d.Message).ToList();
            nodes.Add(new(prefix, "milestone", scenario.Id,
                "Independent acceptance of this explicit run. Archive: " + evaluation.Report.ArchiveStatus +
                "; current applicability: " + evaluation.Report.CurrentApplicability +
                "; execution: " + run.ExecutionStatus +
                "; review-only input changes: " + evaluation.Report.ChangedReviewInputs.Count +
                "; policy reassessment: " + evaluation.Report.PolicyReassessment?.Status + ".",
                evaluation.Report.AcceptanceStatus, "accepted", requirementIds,
                [runPath, evaluations[i], path], [], missing));
        }
        foreach (var observed in snapshot)
            if ((File.Exists(observed.Key) ? Files.Hash(observed.Key) : null) != observed.Value)
                throw new InputException(ErrorCode.ReportSnapshotChanged, "Evidence/review/input changed during project report generation: " + observed.Key);
        foreach (var evaluation in pending)
        {
            Files.WriteNew(evaluation.File, evaluation.Report);
            Files.Pin(pins, evaluation.File, Files.HashTextFile(evaluation.File, normalized));
        }
        EvidenceReportManifest manifest = new(Schema.Version, "evidence-report", sourceReport?.Title ?? project.Id,
            sourceReport?.Scope ?? "Explicit project-run snapshots. Milestone nodes preserve each independently checked archive/applicability/acceptance result. Report freshness concerns this presentation snapshot, not acceptance of every run.",
            pins, [.. nodes, .. sourceReport?.Nodes ?? []], sourceReport?.CodeRegions ?? [],
            ["Producing hosts, build projects and reviewer identities are trusted, not authenticated.", .. sourceReport?.Assumptions ?? []],
            [.. gaps, .. sourceReport?.Gaps ?? []], sourceReport?.SourceInventories, normalized);
        Files.WriteNew(manifestPath, manifest);
        return EvidenceReport.Run(new(["evidence", "report", "--manifest", manifestPath,
            "--output", output, "--format", options.Get("format", "json")]));
    }

    /// <summary>
    /// Environment obligations of a recorded synchronization stage are report assumptions; missing evidence is a gap. With TLA+
    /// targets, the instance coverage summary and its boundary are assumptions, and excluded or uncovered sites are gaps.
    /// </summary>
    private static (List<string> Assumptions, List<string> Gaps) EnvironmentAssumptions(AnalysisStage stage, WorkflowStageResult? recorded, string run)
    {
        if (stage.Kind != "synchronization" || recorded?.Evidence is not { Length: > 0 } evidence ||
            AnalysisDocuments.Read(ProjectAcceptance.SafePath(run, evidence)) is not SynchronizationResult result)
            return ([], []);
        List<string> assumptions = result.Region.Environments.SelectMany(e => e.Obligations.Select(o => "Environment " + e.Id + " (" + e.EnvironmentKind + "): " + o)
                .Concat(e.LockSafe.Select(m => "Environment " + e.Id + " operation " + m +
                    " is lock_safe: it does not block, take region locks or run region code inline."))).ToList();
        List<string> gaps = result.Region.Environments.Where(e => e.Support == "unsupported-assumption")
            .Select(e => "Environment " + e.Id + " obligations have no declared supporting evidence.").ToList();
        if (result.Region.Coverage is { } coverage)
        {
            int Sites(string status) => coverage.Sites.Count(s => s.Status == status);
            assumptions.Add("Instance coverage: " + coverage.Instances.Count(i => i.Status == "declared") + " declared, " +
                coverage.Instances.Count(i => i.Status == "excluded") + " excluded and " + coverage.Instances.Count(i => i.Status == "undeclared") +
                " undeclared instances; " + Sites("bound") + " bound, " + Sites("excluded") + " excluded, " + Sites("unbound") + " unbound and " +
                Sites("unresolved") + " unresolved sites; " + coverage.Contracts.Count(c => c.Status == "matched") + " of " +
                coverage.Contracts.Count + " binds match their kind contracts.");
            assumptions.Add(coverage.Boundary);
            if (Sites("excluded") + coverage.Instances.Count(i => i.Status == "excluded") > 0)
                gaps.Add("Excluded instances and sites are not modeled by the scope's TLA+ targets.");
        }
        return (assumptions, gaps);
    }

    internal static List<ReportMetric> Metrics(WorkflowStageResult? stage, string run,
        Action<string> pin, List<string> incomplete)
    {
        List<ReportMetric> metrics = [];
        void Count(string name, long? value, string unit = "count")
        {
            if (value is long measured) metrics.Add(new(name,
                measured.ToString(System.Globalization.CultureInfo.InvariantCulture), unit));
        }
        if (stage?.Statistics is { } statistics)
        {
            Count("states_generated", statistics.StatesGenerated);
            Count("distinct_states", statistics.DistinctStates);
            Count("states_left", statistics.StatesLeft);
            Count("search_depth", statistics.SearchDepth);
        }
        if (stage?.Evidence is not { Length: > 0 }) return metrics;
        string file = ProjectAcceptance.SafePath(run, stage.Evidence);
        if (!File.Exists(file))
        {
            incomplete.Add("missing-stage-evidence");
            return metrics;
        }
        pin(file);
        if (Files.Hash(file) != stage.Sha256)
        {
            incomplete.Add("inconsistent-stage-evidence");
            return metrics;
        }
        void Reasons(IEnumerable<Issue> diagnostics)
        {
            if (incomplete.Count == 0) return;
            foreach (Issue issue in diagnostics)
                if (!incomplete.Contains(issue.Message, StringComparer.Ordinal)) incomplete.Add(issue.Message);
        }
        IAnalysisResult result = AnalysisDocuments.Read(file);
        Reasons(result.Diagnostics);
        if (result is VeilTraceResult veilTrace)
        {
            Count("recorded_events", veilTrace.EventCount);
            Count("native_graph_states", veilTrace.StateCount);
        }
        if (result is PPacket p)
        {
            if (p.ProofDiagnostics is { } proof)
            {
                Count("verified_invariants", proof.VerifiedInvariants);
                Count("failed_properties", proof.FailedProperties);
                Count("observed_proof_goals", proof.ObservedGoals);
                Count("omitted_proof_goals", proof.OmittedGoals);
            }
            if (p.NativeMetrics is { } native)
            {
                Count("distinct_states", native.DistinctStates);
                Count("timelines", native.Timelines);
                Count("schedules", native.Schedules);
                Count("symbolic_executions", native.SymbolicExecutions);
                Count("maximum_reported_depth", native.MaximumReportedDepth, "steps");
                Count("events_read", native.EventsRead);
                Count("verified_events", native.VerifiedEvents);
                Count("verified_keys", native.VerifiedKeys);
                Count("partition_keys", native.PartitionKeys);
                Count("parser_errors", native.ParserErrors);
                Count("spec_errors", native.SpecErrors);
                Count("out_of_order_errors", native.OutOfOrderErrors);
                Count("unknown_errors", native.UnknownErrors);
            }
        }
        else if (result is VeilResult veil)
        {
            Count("unlinked_model_actions", veil.UnlinkedActions.Count);
            if (veil.Search is { } search)
            {
                Count(veil.Stage == "veil-temporal-check" ? "product_states" : "explored_states", search.ExploredStates);
                Count("properties_checked", search.PropertiesChecked);
                Count("counterexample_states", search.TraceStates);
                Count("stem_states", search.StemStates);
                Count("loop_states", search.LoopStates);
            }
            else Count("proof_obligations", veil.Proofs.Count);
            Count("linked_bindings", veil.Bindings.Count);
        }
        else if (result is DafnyResult dafny)
        {
            DafnyResult packet = dafny;
            if (packet.ProofTimings is { } timings)
            {
                Count("observed_proof_efforts", timings.ObservedEfforts);
                Count("omitted_proof_efforts", timings.OmittedEfforts);
                for (int i = 0; i < timings.Efforts.Count; i++)
                {
                    DafnyProofEffort effort = timings.Efforts[i];
                    string name = "native_proof_effort." + (i + 1) + "." + effort.Name;
                    metrics.Add(new(name, effort.DurationSeconds.ToString("R",
                        System.Globalization.CultureInfo.InvariantCulture), "seconds"));
                    Count(name + ".resource_count", effort.ResourceCount, "solver-resource-units");
                }
            }
            if (packet.ProofDiagnostics is { } proof)
            {
                Count("verified_obligations", proof.VerifiedObligations);
                Count("errors", proof.Errors);
                Count("observed_proof_goals", proof.ObservedGoals);
                Count("omitted_proof_goals", proof.OmittedGoals);
                if (incomplete.Count > 0)
                    foreach (DafnyProofGoal goal in proof.Goals)
                        if (!incomplete.Contains(goal.Message, StringComparer.Ordinal)) incomplete.Add(goal.Message);
            }
        }
        else if (result is ApalachePacket apalache)
        {
            foreach (ApalacheProcessResult process in apalache.Processes)
            {
                metrics.Add(new("native_process." + process.Id, process.DurationSeconds.ToString(
                    "R", System.Globalization.CultureInfo.InvariantCulture), "seconds"));
                foreach (ApalachePhaseTiming phase in process.PhaseTimings)
                    metrics.Add(new("native_log_interval." + process.Id + ".pass-" + phase.Pass + "." + phase.Phase,
                        phase.DurationSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture), "seconds"));
            }
        }
        return metrics;
    }
}
