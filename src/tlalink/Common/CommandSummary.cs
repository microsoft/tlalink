namespace TlaLink;

public static class CommandSummary
{
    public static CommandSummaryResult Create(object value, CliOptions options) => Create(value, options, null);

    internal static CommandSummaryResult Create(object value, CliOptions options, AcceptanceWorklist? worklist)
    {
        CommandSummaryResult result = value switch {
            ToolchainRestoreResult restore => new ToolchainRestoreSummary(restore.Status, restore.Directory,
                restore.Tools, restore.Boundary),
            AcceptanceResult acceptance => Acceptance(acceptance, worklist),
            WorkflowRun run => Workflow(run),
            ProjectPlan plan => new ProjectPlanSummary(plan.Kind, plan.Project, plan.Status, plan.AnnotationVersion,
                plan.Primitives.Select(p => new PlannedPrimitiveView(p.Scope, p.Primitive.Id, p.Primitive.PrimitiveKind,
                    p.Primitive.Type, p.Module, p.Primitive.Operations.Count, p.Primitive.Verification.Scenarios,
                    p.Primitive.Verification.Inspection, p.InspectionStatus, p.InspectionOrigin, p.Primitive.DependsOn ?? [],
                    p.Guarantees.Select(g => new GuaranteeSummary(g.Guarantee, g.Status)).ToList(), p.OutstandingGuarantees,
                    p.Boundary)).ToList(),
                plan.Regions.Select(r => Region(r.Region, r.Role, r.Stages)).ToList(),
                plan.CheckCoverage.Select(Coverage).ToList(), plan.Diagnostics,
                plan.Scenarios.Select(s => new PlannedScenarioSummary(s.Id, s.Stages.Select(stage =>
                    new PlannedStageSummary(stage.Id, stage.Kind, stage.DependsOn, stage.RequestedResources,
                        stage.Resources, stage.Fingerprint, stage.Stored, stage.Primitives, stage.Assumptions)).ToList())).ToList(),
                plan.ReviewStatus, plan.Boundary),
            SourceInventoryResult inventory => new SourceInventorySummary(inventory.Status, inventory.AnnotationVersion,
                inventory.SourceCount, inventory.MemberCount, inventory.CallCount, inventory.AwaitCount,
                inventory.Compiler, inventory.Diagnostics, inventory.Boundaries),
            SourceSymbolsResult symbols => new SourceSymbolsSummary(symbols.Status, symbols.Query,
                symbols.MatchCount, symbols.Symbols, symbols.Compiler, symbols.Sources, symbols.Details,
                symbols.ReferenceCount, symbols.CallCount, symbols.Diagnostics, symbols.Boundaries),
            Packet packet => new SourceReviewSummary(packet.Command, packet.LinksStatus, packet.CoverageStatus,
                packet.ConformanceStatus, packet.Diagnostics),
            IntegratedPacket packet => new IntegratedSummary(packet.Command, packet.Status, packet.LinksStatus,
                packet.CoverageStatus, packet.ProofStatus, packet.AuditStatus, packet.ConformanceStatus,
                packet.CorrespondenceStatus, packet.SourceObligationsStatus, packet.ProvenanceStatus,
                packet.SourceObligations.Select(o => new SourceObligationSummary(o.Obligation, o.Status, o.Reason)).ToList(),
                packet.Stages, packet.Diagnostics, packet.Boundaries),
            IntegratedResult packet => new IntegratedSummary(packet.Command, packet.Status, packet.LinksStatus,
                packet.CoverageStatus, packet.ProofStatus, packet.AuditStatus, packet.ConformanceStatus,
                packet.CorrespondenceStatus, packet.SourceObligationsStatus,
                packet.ProvenanceStatus,
                packet.SourceObligations.Select(o => new SourceObligationSummary(o.Obligation, o.Status, o.Reason)).ToList(),
                packet.Stages.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
                packet.Diagnostics.ToList(), packet.Boundaries.ToList()),
            ApalachePacket packet => new ApalacheSummary(packet.Status, packet.Claim, packet.Mode, packet.Directory,
                packet.Processes.Select(p => new ProcessSummary(p.Id, p.ExitCode, p.TimedOut, p.DurationSeconds)).ToList(),
                packet.Diagnostics, packet.Boundaries)
                {
                    PhaseTimings = packet.Processes.Where(p => p.PhaseTimings.Count > 0)
                        .ToDictionary(p => p.Id, p => p.PhaseTimings, StringComparer.Ordinal)
                },
            PPacket packet => new PAnalysisSummary(packet.Command, packet.Status, packet.Claim, packet.LinksStatus,
                packet.ProvenanceStatus, packet.Processes.Select(p => new ProcessSummary(p.Label, p.ExitCode,
                    p.TimedOut, null)).ToList(), packet.Diagnostics, packet.Boundaries)
                { ProofDiagnostics = packet.ProofDiagnostics, NativeMetrics = packet.NativeMetrics },
            VeilResult v => new VeilSummary(v.Status, v.Claim, v.Directory, v.Properties, v.Proofs.Count, v.Bindings, v.Diagnostics, v.Boundary,
                v.Stage, v.Search, v.Fairness, v.Steps.Take(32).ToList(), Math.Max(0, v.Steps.Count - 32),
                v.UnlinkedActions),
            VeilTraceResult trace => new VeilTraceSummary(trace.Status, trace.Claim, trace.Directory,
                trace.EventCount, trace.StateCount, trace.HiddenActions, trace.Diagnostics, trace.Boundary)
                { Matching = trace.Matching is { } match
                    ? new(match.Status, match.ExploredStates, match.QueuedStates, match.ProductStateLimit,
                        match.Witness.Take(32).ToList(), Math.Max(0, match.Witness.Count - 32),
                        match.Frontier, match.IncompleteReason)
                    : null },
            DafnyResult native => new DafnySummary(native.Status, native.Claim, native.Directory, native.ProofStatus,
                native.AuditStatus, native.Stages, native.Diagnostics, native.Boundary)
                { ProofDiagnostics = native.ProofDiagnostics, ProofTimings = native.ProofTimings },
            LeanCilResult native => new LeanCilSummary(native.Status, native.Claim, native.Methods, native.Diagnostics, native.Boundary),
            CSharpRegressionResult regression => new RegressionSummary(regression.Status, regression.Claim,
                regression.Directory, regression.Diagnostics, regression.Boundary),
            RustTraceResult rust => new RustTraceSummary(rust.Status, rust.Claim, rust.Directory,
                rust.EventCount, rust.Diagnostics, rust.Boundary),
            RustSourceResult rust => new RustSourceSummary(rust.Status, rust.Claim, rust.Directory,
                rust.Symbols.Count, rust.Calls.Count, rust.References.Count, rust.Diagnostics, rust.Native.Limitations, rust.Compiler),
            RustLinksResult links => new RustLinksSummary(links.Status, links.Language, links.Links, links.Diagnostics, links.Boundary),
            RustLinkEditResult edit => new RustLinkEditSummary(edit.Status, edit.Binding, edit.Source, edit.Edit, edit.Boundary),
            IntegratedEvidenceInspection inspection => new EvidenceInspectionSummary(inspection.Kind,
                inspection.ArchiveStatus, inspection.CurrentApplicability, inspection.Diagnostics,
                inspection.SemanticStatus, inspection.RecordedStatus, inspection.AcceptanceStatus, Boundary: inspection.Boundary),
            StageEvidenceInspection inspection => new EvidenceInspectionSummary(inspection.Kind,
                inspection.ArchiveStatus, inspection.CurrentApplicability, inspection.Diagnostics,
                inspection.SemanticStatus, inspection.RecordedStatus, inspection.AcceptanceStatus, Boundary: inspection.Boundary),
            PEvidenceResult inspection => new EvidenceInspectionSummary(inspection.Kind, inspection.ArchiveStatus,
                inspection.CurrentApplicability, inspection.Diagnostics, Status: inspection.Status),
            ApalacheEvidenceResult inspection => new EvidenceInspectionSummary(inspection.Kind,
                inspection.ArchiveStatus, inspection.CurrentApplicability, inspection.Diagnostics,
                AnalysisStatus: inspection.AnalysisStatus, Boundary: inspection.Boundary),
            PreparedSources prepared => new PreparedSummary(prepared.Kind, prepared.Status,
                prepared.FileCount, prepared.MutatedFileCount, prepared.Boundary),
            PreparedSourcesInspection inspection => new PreparedSummary(inspection.Kind, inspection.Status,
                inspection.FileCount, inspection.MutatedFileCount, inspection.Boundary),
            ReportResult report => new ReportSummary(report.Status, report.CurrentApplicability, report.Nodes,
                report.CodeRegions, report.InputFiles, report.Diagnostics, report.Boundary) { Output = report.Output },
            CampaignResult campaign => new CampaignSummary(campaign.Status, campaign.Campaign, campaign.Title,
                campaign.Entries.Count, campaign.HumanDecisions.Count, campaign.Diagnostics.Count,
                campaign.Diagnostics.Take(10).ToList(), Math.Max(0, campaign.Diagnostics.Count - 10), campaign.Boundary),
            ProjectSchemaResult schema => new SchemaSummary(schema.Status, schema.Path),
            TextPinResult pin => new TextPinSummary(pin.Path, pin.NormalizedLineHashing, pin.Sha256, pin.Boundary),
            RecordedReview review => new RecordedReviewSummary(review.Path, new(review.Decision.Obligation,
                review.Decision.Disposition, review.Decision.Reviewer, review.Decision.Rationale,
                review.Decision.Origin, review.Decision.Selection), review.Boundary),
            ModelInputsResult inputs => new ModelInputsSummary(inputs.Command, inputs.Status, inputs.Diagnostics),
            SynchronizationResult synchronization => new SynchronizationSummary(synchronization.Status,
                Region(synchronization.Region, "stage", []), synchronization.Boundary),
            InstrumentManifest manifest => new InstrumentationSummary(manifest.AnnotationVersion, manifest.Boundary),
            ProjectExpansion expansion => new ProjectExpansionSummary(expansion.Project),
            LinkMaintenanceResult links => new LinkMaintenanceSummary(links.Action, links.Status, links.Target,
                links.Language, links.Links.Select(l => new MaintainedLinkSummary(l.Binding.Id, l.Binding.Reason,
                    l.Binding.Source, new(l.Endpoint.Name, l.Endpoint.Scope, l.Endpoint.Kind, l.Endpoint.Location),
                    l.Captures)).ToList(), links.Edit, links.Diagnostics, links.Boundary),
            LinkMigrationResult migration => new LinkMigrationSummary(migration.Status, migration.Scope,
                migration.ReadOnly, migration.StripSource, migration.BindingCount, migration.ExclusionCount,
                migration.Files, migration.Applied, migration.Boundary),
            GcPlan plan => GarbageCollection(plan),
            GcApplyResult apply => new GcApplySummary(apply.Status, apply.Store, apply.Plan, apply.StartedAt,
                apply.ReadOnly, apply.DeletionAuthorized, apply.DeletedUnits, apply.PendingUnits,
                apply.PartialUnit, apply.RemovedFileCount, apply.Diagnostics, apply.Boundaries),
            CommandFailure failure => new FailureSummary(failure.Command, failure.Status, failure.Diagnostics),
            ExecutionReceipt execution => new ExecutionSummary(execution.Boundary),
            TraceValidationResult trace => new TraceSummary(trace.Command, trace.Status, trace.Diagnostics,
                trace.RequestedResources, trace.Resources),
            TlcResult tlc => new TlcSummary(tlc.Status, tlc.Diagnostics, tlc.Fingerprint,
                tlc.RequestedResources, tlc.Resources, tlc.Statistics, tlc.Boundaries),
            StageCheckResult check => new StageCheckSummary(check.Project, check.Scenario, check.Stage,
                check.Status, check.Outcome, check.Fingerprint, check.Key, check.Family, check.Entry,
                check.DurationSeconds, check.RequestedResources, check.Resources, check.TimeoutSeconds,
                check.Statistics, check.Diagnostics, check.Boundary),
            _ => throw new InputException(ErrorCode.InvalidCommandOutput,
                "No typed command summary is declared for " + value.GetType().Name + ".")
        };
        List<string> runs = options.Many("run").Select(FilePaths.Full).ToList();
        return result with {
            Output = options.Optional("output") is string output ? FilePaths.Full(output) : result.Output,
            Result = options.Optional("result") is string receipt ? FilePaths.Full(receipt) : result.Result,
            Run = runs.Count == 1 ? runs[0] : result.Run,
            Runs = runs.Count > 1 ? runs : null
        };
    }

    private static CoverageSummary Coverage(CheckCoverage c) =>
        new(c.Id, c.Kind, c.Scenario, c.Status, c.Requirements, c.Gaps);

    private static RegionSummary Region(SynchronizationRegionReport region, string role, List<string> stages) =>
        new(region.Scope, role, stages, region.Status, region.Files.Count, region.Sites,
            region.Primitives.Select(p => new RegionPrimitiveSummary(p.Id, p.Origin,
                p.Guarantees.Select(g => new GuaranteeSummary(g.Guarantee, g.Status)).ToList())).ToList(),
            region.Environments.Select(e => new RegionEnvironmentSummary(e.Id, e.EnvironmentKind, e.LockSafe, e.Obligations,
                e.Evidence, e.Support)).ToList(), region.Diagnostics, region.Coverage is not { } coverage ? null :
                new(coverage.Sites.Count(s => s.Status == "bound"), coverage.Sites.Count(s => s.Status == "excluded"),
                    coverage.Sites.Count(s => s.Status == "unbound"), coverage.Sites.Count(s => s.Status == "unresolved"),
                    coverage.Instances, coverage.Contracts));

    private static AcceptanceSummary Acceptance(AcceptanceResult result, AcceptanceWorklist? worklist)
    {
        AcceptanceSummary summary = new(result.Project, result.Scenario, result.ExecutionStatus,
            result.ArchiveStatus, result.CurrentApplicability, result.AcceptanceStatus,
            result.Requirements.Select(r => new RequirementSummary(r.Id, r.Status, r.Missing)).ToList(),
            result.Diagnostics, result.CheckCoverage.Select(Coverage).ToList(), result.Primitives,
            result.Reviews.Select(r => new ReviewSummary(r.Obligation, r.Status, r.Decision?.Disposition,
                r.Decision?.Reviewer, r.Decision?.Rationale, r.Decision?.RecordedAt, r.Decision?.Origin,
                r.Claim, r.HumanDecision, r.Decision?.Selection)).ToList(),
            result.NextActions, result.Boundary) { Run = result.Run, ChangedReviewInputs = result.ChangedReviewInputs,
                PolicyReassessment = result.PolicyReassessment,
                PolicyReassessmentStatus = result.PolicyReassessment?.Status,
                NextSteps = result.NextSteps, Assumptions = result.Assumptions };
        return worklist == null ? summary : worklist.Apply(summary);
    }

    private static WorkflowRunSummary Workflow(WorkflowRun run)
    {
        List<WorkflowStageSummary> stages = run.Stages.Select(s => new WorkflowStageSummary(s.Id, s.Kind,
            s.ExecutionStatus, s.Outcome, s.DurationSeconds, s.Evidence, s.Diagnostics, s.Statistics,
            s.RequestedResources, s.Resources, s.StoredResults?.Any(r => r.Primary && r.Origin == "reused") == true)).ToList();
        int reused = stages.Count(s => s.Reused);
        return new(run.Project, run.Scenario, run.ExecutionStatus, run.AcceptanceStatus, stages,
            run.Diagnostics, new(reused, stages.Count - reused),
            run.Primitives.Select(p => new ResolvedPrimitiveView(p.Scope, p.Primitive.Id, p.Primitive.PrimitiveKind,
                p.Primitive.Type, p.Module, p.Primitive.Operations.Count)).ToList());
    }

    private static GcPlanSummary GarbageCollection(GcPlan plan)
    {
        const int limit = 10;
        return new(plan.Status, plan.Store, plan.Retention, plan.PlannedAt, plan.GraceHours,
            plan.ReadOnly, plan.DeletionAuthorized, plan.Counts,
            plan.Entries.Take(limit).Select(e => new GcEntrySummary(e.Path, e.Status, e.LogicalBytes,
                e.RecheckRequired, e.Reasons.Count, e.Dependencies.Count)).ToList(),
            plan.ProtectedPaths.Take(limit).ToList(),
            plan.ChangedInputs.Take(limit).Select(i => new GcInputSummary(i.Path, i.Status, i.Consumers.Count)).ToList(),
            plan.Recheck.Take(limit).Select(r => new GcRecheckSummary(r.Path, r.Kind, r.Scope,
                r.ChangedInputs.Count, r.AffectedBy.Count, r.Actions)).ToList(),
            plan.Diagnostics.Take(limit).ToList(), plan.Boundaries,
            new(StringComparer.Ordinal) {
                ["entries"] = Math.Max(0, plan.Entries.Count - limit),
                ["protected_paths"] = Math.Max(0, plan.ProtectedPaths.Count - limit),
                ["changed_inputs"] = Math.Max(0, plan.ChangedInputs.Count - limit),
                ["recheck"] = Math.Max(0, plan.Recheck.Count - limit),
                ["diagnostics"] = Math.Max(0, plan.Diagnostics.Count - limit)
            });
    }
}
