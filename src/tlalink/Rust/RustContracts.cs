namespace TlaLink;

public sealed record RustTraceAnalysis(int SchemaVersion, string Kind, string Scope, string Target,
    string CargoManifest, string Binary, List<string> Sources, ToolPin Cargo, ToolPin Rustc, string TlcConfig);

public sealed record RustCompilerContext(string Cargo, string Rustc, string Version, string Host,
    string Sysroot, string TargetLibraryDirectory, List<string> LibraryInputs, string Workspace,
    string CargoManifest, string BinaryName);

public sealed record RustTraceResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Config, string ConfigSha256, string Directory, int TimeoutSeconds,
    TraceValidationResult Validation, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary)
    : IAnalysisResult, IArtifactEvidence;
