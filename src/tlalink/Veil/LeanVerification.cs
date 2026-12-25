namespace TlaLink;

public sealed record LeanVerificationAnalysis(int SchemaVersion, string Kind, List<string> Sources,
    string Module, List<string> Theorems, List<string>? AllowedAxioms = null);
public sealed record LeanVerificationResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Config, string ConfigSha256, string Module, List<string> Theorems,
    List<string> Axioms, List<string> UnexpectedAxioms,
    Dictionary<string, string> Fingerprints, Dictionary<string, string> Artifacts,
    List<Issue> Diagnostics, string Boundary) : IAnalysisResult, IArtifactEvidence;

internal static class LeanVerification
{
    internal static LeanVerificationAnalysis Load(string config, Dictionary<string, string> pins)
    {
        LeanVerificationAnalysis analysis = ProjectInputs.Read<LeanVerificationAnalysis>(config);
        Files.Pin(pins, config, Files.Hash(config));
        if (analysis.SchemaVersion != Schema.Version || analysis.Kind != "lean-verification" ||
            analysis.Sources.Count == 0 || analysis.Sources.Count > 100 ||
            analysis.Sources.Any(source => Path.GetFileName(source) != source ||
                !Path.GetExtension(source).Equals(".lean", StringComparison.OrdinalIgnoreCase)) ||
            analysis.Sources.Distinct(StringComparer.OrdinalIgnoreCase).Count() != analysis.Sources.Count ||
            !System.Text.RegularExpressions.Regex.IsMatch(analysis.Module, "^[A-Za-z_][A-Za-z0-9_]*$") ||
            analysis.Theorems.Count == 0 || analysis.Theorems.Count > 100 ||
            analysis.Theorems.Any(theorem => !System.Text.RegularExpressions.Regex.IsMatch(
                theorem, "^[A-Za-z_][A-Za-z0-9_.]*$")) ||
            analysis.Theorems.Distinct(StringComparer.Ordinal).Count() != analysis.Theorems.Count ||
            (analysis.AllowedAxioms ?? []).Any(axiom => !System.Text.RegularExpressions.Regex.IsMatch(
                axiom, "^[A-Za-z_][A-Za-z0-9_.]*$")) ||
            (analysis.AllowedAxioms ?? []).Distinct(StringComparer.Ordinal).Count() != (analysis.AllowedAxioms ?? []).Count)
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "Lean verification requires simple explicit .lean sources, one module and 1..100 unique theorem names.");
        string directory = Path.GetDirectoryName(config)!;
        foreach (string source in analysis.Sources)
        {
            string path = FilePaths.Full(source, directory);
            if (!File.Exists(path)) throw new InputException(ErrorCode.InvalidWorkflowInput, "Missing Lean source: " + path);
            Files.Pin(pins, path, Files.Hash(path));
        }
        if (!analysis.Sources.Contains(analysis.Module + ".lean", StringComparer.OrdinalIgnoreCase))
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Lean verification module must be one of the selected sources.");
        return analysis;
    }

    internal static LeanVerificationResult Run(string config, string output, int timeout)
    {
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        LeanVerificationAnalysis analysis = Load(config, pins);
        Program.PinTool(pins);
        VeilBackend.PinTools(pins, timeout);
        Directory.CreateDirectory(output);
        string directory = Path.GetDirectoryName(config)!;
        foreach (string source in analysis.Sources)
            File.Copy(FilePaths.Full(source, directory), Path.Combine(output, source));
        File.WriteAllLines(Path.Combine(output, "sources.txt"), analysis.Sources);
        File.WriteAllLines(Path.Combine(output, "theorems.txt"), analysis.Theorems);
        string script = Path.Combine(AppContext.BaseDirectory, "veil.sh");
        Files.Pin(pins, script, Files.Hash(script));
        File.Copy(script, Path.Combine(output, "veil.sh"));
        string host = ProjectWorkflow.Executable(OperatingSystem.IsWindows() ? "wsl" : "bash");
        List<string> arguments = OperatingSystem.IsWindows()
            ? ["-d", "Ubuntu", "--exec", "bash", "veil.sh", "verify", analysis.Module]
            : ["veil.sh", "verify", analysis.Module];
        var process = ProjectWorkflow.Invoke(host, arguments, output, timeout, "lean", allowFailure: true);
        List<string> axioms = [];
        if (process.ExitCode == 0)
        {
            string audit = Files.Read(Path.Combine(output, "theorem-audit.log"));
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(
                audit, @"depends on axioms:\s*\[(.*?)\]", System.Text.RegularExpressions.RegexOptions.Singleline))
                axioms.AddRange(match.Groups[1].Value.Split(',')
                    .Select(axiom => string.Concat(axiom.Where(c => !char.IsWhiteSpace(c))))
                    .Where(axiom => axiom.Length > 0));
            axioms = axioms.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        }
        List<string> unexpected = axioms.Except(analysis.AllowedAxioms ?? [], StringComparer.Ordinal).ToList();
        List<Issue> diagnostics = process.ExitCode != 0 ?
            [new(ErrorCode.WorkflowStageFailed, "Lean kernel verification failed; see retained lean.log.")]
            : unexpected.Count > 0
                ? [new(ErrorCode.LeanUnexpectedAxiom,
                    "Lean theorems depend on undeclared axioms: " + string.Join(", ", unexpected))]
                : [];
        Dictionary<string, string> artifacts = Directory.EnumerateFiles(output)
            .Where(file => Path.GetFileName(file) != "result.json")
            .ToDictionary(file => Path.GetFileName(file), Files.Hash, StringComparer.Ordinal);
        string status = process.ExitCode != 0 ? "incomplete" : unexpected.Count > 0 ? "rejected" : "passed";
        return new(Schema.Version, "lean-verification-result", status,
            "lean-kernel-theorems", config, Files.Hash(config), analysis.Module, analysis.Theorems,
            axioms, unexpected,
            pins, artifacts, diagnostics,
            "Pinned Lean kernel compilation with warnings-as-errors, named theorem checks and enforced axiom allowlist; no C# correspondence or model adequacy claim.");
    }
}
