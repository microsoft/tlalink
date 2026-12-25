namespace TlaLink;

public sealed record RustTraceAnalysis(int SchemaVersion, string Kind, string Scope, string Target,
    string CargoManifest, string Binary, List<string> Sources, ToolPin Cargo, ToolPin Rustc, string? TlcConfig,
    List<string>? ContextInputs = null, string? SourceAnalysis = null, string Backend = "tlc",
    string? Module = null, Dictionary<string, string>? Parameters = null, int StateLimit = 10000,
    int ProductStateLimit = 100000);

public sealed record RustCompilerContext(string Cargo, string Rustc, string Version, string Host,
    string Sysroot, string TargetLibraryDirectory, List<string> LibraryInputs, string Workspace,
    string CargoManifest, string BinaryName, List<string>? ContextInputs = null);

public sealed record RustTraceResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Config, string ConfigSha256, string Directory, int TimeoutSeconds,
    TraceValidationResult? Validation, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary)
    : IAnalysisResult, IArtifactEvidence
{
    public RustVeilEvidence? Veil { get; init; }
    public int EventCount => Validation?.EventCount ?? Veil?.EventCount ?? 0;
}
public sealed record RustVeilEvidence(string Model, int EventCount, VeilNative Native, VeilGraph Graph,
    List<EventBinding> Events, List<string> Hidden, VeilTraceMatch Matching);
