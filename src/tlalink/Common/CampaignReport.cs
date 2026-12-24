using System.Text;

namespace TlaLink;

public sealed record CampaignEntry(string Id, string Project, string Run);
public sealed record CampaignManifest(int SchemaVersion, string Kind, string Id, string Title,
    List<CampaignEntry> Entries);
public sealed record CampaignEntryResult(string Id, string Project, string Scenario, string Run,
    string ArchiveStatus, string CurrentApplicability, string AcceptanceStatus);
public sealed record CampaignDecision(string Entry, string Project, string Obligation, string Status,
    string Claim, HumanDecision Decision, string? Selection);
public sealed record CampaignResult(int SchemaVersion, string Kind, string Status, string Campaign,
    string Title, List<CampaignEntryResult> Entries, List<CampaignDecision> HumanDecisions,
    List<Issue> Diagnostics, string Boundary) : IAnalysisResult;

public static class CampaignReport
{
    public static int Run(CliOptions options)
    {
        string manifestPath = FilePaths.Full(options.Required("manifest"));
        CampaignManifest manifest = ProjectInputs.Read<CampaignManifest>(manifestPath);
        if (manifest.SchemaVersion != Schema.Version || manifest.Kind != "analysis-campaign" ||
            !Schema.IsStableId(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Title) ||
            manifest.Entries.Count is < 1 or > 100 ||
            manifest.Entries.Any(entry => !Schema.IsStableId(entry.Id) ||
                string.IsNullOrWhiteSpace(entry.Project) || string.IsNullOrWhiteSpace(entry.Run)) ||
            manifest.Entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != manifest.Entries.Count)
            throw new InputException(ErrorCode.InvalidReportInput,
                "Campaigns require schema/kind, a stable ID, title and 1..100 unique explicit project/run entries.");

        string declaring = Path.GetDirectoryName(manifestPath)!;
        List<CampaignEntryResult> entries = [];
        List<CampaignDecision> decisions = [];
        List<Issue> diagnostics = [];
        foreach (CampaignEntry entry in manifest.Entries)
        {
            string projectPath = FilePaths.Full(entry.Project, declaring);
            string run = FilePaths.Full(entry.Run, declaring);
            try
            {
                var (project, policy) = ProjectInputs.Load(projectPath);
                AcceptanceResult acceptance = ProjectAcceptance.Evaluate(projectPath, project, policy, run).Report;
                entries.Add(new(entry.Id, project.Id, acceptance.Scenario, acceptance.Run,
                    acceptance.ArchiveStatus, acceptance.CurrentApplicability, acceptance.AcceptanceStatus));
                foreach (ReviewResult review in acceptance.Reviews.Where(review => review.HumanDecision != null))
                    decisions.Add(new(entry.Id, project.Id, review.Obligation, review.Status,
                        review.Claim, review.HumanDecision!, review.Decision?.Selection));
                diagnostics.AddRange(acceptance.Diagnostics.Select(diagnostic =>
                    diagnostic with { Message = entry.Id + ": " + diagnostic.Message }));
            }
            catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                entries.Add(new(entry.Id, entry.Project, "", entry.Run, "unavailable", "unavailable", "not-accepted"));
                diagnostics.Add(new(ErrorCode.InvalidReportInput, entry.Id + ": " + error.Message));
            }
        }
        decisions = decisions.GroupBy(decision => (decision.Project, decision.Obligation))
            .Select(group => {
                CampaignDecision first = group.First();
                string status = group.Select(decision => decision.Status).Distinct(StringComparer.Ordinal).ToList() is [string oneStatus]
                    ? oneStatus : "inconsistent";
                string? selection = group.Select(decision => decision.Selection).Distinct(StringComparer.Ordinal).ToList() is [string oneSelection]
                    ? oneSelection : null;
                return first with {
                    Entry = string.Join(", ", group.Select(decision => decision.Entry).Distinct(StringComparer.Ordinal)),
                    Status = status,
                    Selection = selection
                };
            }).OrderBy(decision => decision.Project, StringComparer.Ordinal)
            .ThenBy(decision => decision.Obligation, StringComparer.Ordinal).ToList();

        string status = diagnostics.Any(diagnostic => diagnostic.Severity == "error") ? "incomplete" :
            entries.All(entry => entry.AcceptanceStatus == "accepted") ? "accepted" : "not-accepted";
        CampaignResult result = new(Schema.Version, "campaign-result", status, manifest.Id, manifest.Title,
            entries, decisions, diagnostics,
            "Explicit multi-project acceptance aggregation; no implicit run selection, proof composition or authenticated human identity.");
        string output = FilePaths.Full(options.Required("output"));
        Files.WriteNew(output + ".json", result);
        using (FileStream stream = new(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(new UTF8Encoding(false).GetBytes(Markdown(result)));
        ProjectWorkflow.Render(result, options);
        return status switch { "accepted" => 0, "not-accepted" => 1, _ => 2 };
    }

    private static string Markdown(CampaignResult result)
    {
        StringBuilder text = new();
        text.AppendLine("# " + result.Title).AppendLine();
        text.AppendLine("Status: **" + result.Status + "**").AppendLine();
        text.AppendLine("| Entry | Project / scenario | Archive / current / acceptance |");
        text.AppendLine("|---|---|---|");
        foreach (CampaignEntryResult entry in result.Entries)
            text.AppendLine($"| {Escape(entry.Id)} | {Escape(entry.Project + " / " + entry.Scenario)} | " +
                $"{Escape(entry.ArchiveStatus + " / " + entry.CurrentApplicability + " / " + entry.AcceptanceStatus)} |");
        text.AppendLine().AppendLine("## Human decisions").AppendLine();
        if (result.HumanDecisions.Count == 0)
            text.AppendLine("None.");
        foreach (CampaignDecision decision in result.HumanDecisions)
        {
            text.AppendLine("### " + decision.Decision.Question).AppendLine();
            text.AppendLine("Status: **" + decision.Status + "**  ");
            text.AppendLine("Affected claim: " + decision.Claim + "  ");
            foreach (DecisionOption option in decision.Decision.Options)
                text.AppendLine($"- [{(decision.Selection == option.Id ? "x" : " ")}] **{option.Label}** - {option.Consequence}");
            text.AppendLine();
            text.AppendLine("Recommendation: **" + decision.Decision.RecommendedOption + "** - " +
                decision.Decision.Recommendation).AppendLine();
        }
        if (result.Diagnostics.Count > 0)
        {
            text.AppendLine("## Diagnostics").AppendLine();
            foreach (Issue diagnostic in result.Diagnostics.Take(20))
                text.AppendLine($"- `{diagnostic.Code}` {diagnostic.Message}");
            if (result.Diagnostics.Count > 20)
                text.AppendLine($"- ... {result.Diagnostics.Count - 20} more diagnostics in the JSON result.");
        }
        return text.ToString();
    }

    private static string Escape(string value) => value.Replace("|", "\\|", StringComparison.Ordinal);
}
