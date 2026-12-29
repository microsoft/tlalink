using System.Text.Json;
using System.Text.Json.Serialization;

namespace TlaLink;

public sealed record LeanCilTools(ToolPin Dotnet, ToolPin Leancil, ToolPin Lean, ToolPin Lake);
public sealed record LeanCilImport(string Path, string Sha256, string? Assembly = null,
    string? Implementation = null, string? ImplementationSha256 = null, string? InterfaceSha256 = null);
public sealed record LeanCilMethod(string Binding, string CilSignature, List<string> TypeArguments,
    string Proof, string Theorem, List<string> Imports);
public sealed record LeanCilAnalysis(int SchemaVersion, string Kind, string Name, string Assembly,
    string Configuration, string TargetFramework, LeanCilTools Tools, List<string> Sources,
    List<string> References, List<LeanCilImport> ContractImports, string CorrespondenceScope,
    List<LeanCilMethod> Methods, string? FrameworkSource = null,
    string? FrameworkRevision = null, string? ExternalEffects = null,
    string? FrameworkRepository = null);
public sealed record LeanCilMethodResult(string BindingId, string RoslynSymbol, string CilSignature,
    List<string> TypeArguments, string Proof, string Theorem, string Status, string? IncompleteReason,
    List<LeanCilBlocker> Blockers, string? ClosureSha256, string? ExtractedLeanSha256,
    string? LibraryKey, List<string> LibraryModules, List<string> Axioms, double ElapsedMs);
public sealed record LeanCilResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Config, string ConfigSha256, int TimeoutSeconds, CompilerProfile Compiler,
    List<LeanCilMethodResult> Methods, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary)
    : IAnalysisResult, IArtifactEvidence;
public sealed record LeanCilSummary(string Status, string Claim, List<LeanCilMethodResult> Methods,
    List<Issue> Diagnostics, string Boundary) : CommandSummaryResult("leancil-result");

public sealed record LeanCilBlockerSite(string Method, int? IlOffset, string? Instruction,
    string? Source, string Message);
public sealed record LeanCilBlockerReach(string Signature, string Profile, List<List<string>> Chains);
public sealed record LeanCilBlocker(string Id, string Construct, List<LeanCilBlockerSite> Sites,
    List<LeanCilBlockerReach> Entries);
internal sealed record LeanCilAdmissionEntry(string Signature, List<string> TypeArguments, string Profile,
    string Status, string? Method, string? Reason, int? ReachableMethods, List<string> Blockers);
internal sealed record LeanCilNativeBlockerReach(string Signature, string Profile, List<List<int>> Chains);
internal sealed record LeanCilNativeBlocker(string Id, string Construct, List<LeanCilBlockerSite> Sites,
    List<LeanCilNativeBlockerReach> Entries);
internal sealed record LeanCilAdmission(int Schema, string AssemblySha256, string ExtractorSha256,
    List<LeanCilAdmissionEntry> Entries, List<string> Methods, List<LeanCilNativeBlocker> Blockers,
    string? ExternalEffectsSha256 = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilRequestEntry(string Signature, string Profile, List<string> TypeArguments);
internal sealed record LeanCilRequest(List<LeanCilRequestEntry> Entries);
internal sealed record LeanCilLakePackage(string Type, string Name, string Scope, bool Inherited,
    string ConfigFile, string ManifestFile, string Url, string Rev, string InputRev, string SubDir);
internal sealed record LeanCilLakeManifest(string Version, string PackagesDir, List<LeanCilLakePackage> Packages,
    string Name, string LakeDir, bool FixedToolchain);
internal sealed record LeanCilClosureMethod(string Signature, int Token)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilClosure(int Schema, string AssemblySha256, string GeneratedSha256,
    string ExtractorSha256, string Entry, List<string> EntryTypeArguments, List<LeanCilClosureMethod> Methods,
    LeanCilNativeEffects? ExternalEffects = null,
    List<LeanCilNativeInterfaceContract>? InterfaceContracts = null,
    LeanCilNativeInterfaceAssumptions? InterfaceAssumptions = null,
    List<LeanCilNativeAssumedCall>? AssumedCalls = null,
    LeanCilNativeCallAssumptions? CallAssumptions = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilNativeEffects(string Path, string Sha256, string Boundary);
internal sealed record LeanCilNativeInterfaceContract(int Slot, string Identity, string Member,
    string ContractConstant, string ContractKind, int ParameterCount, bool ReturnsValue);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LeanCilNativeInterfaceAssumptions(List<LeanCilNativeInterfaceMember> Contracts,
    List<LeanCilNativeInterfaceSource> Sources);
internal sealed record LeanCilNativeInterfaceMember(string Member, string ContractConstant);
internal sealed record LeanCilNativeInterfaceSource(string Module, string Path, string Sha256);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LeanCilNativeAssumedCall(int? Slot, string Identity, string Member,
    string? ContractConstant, string ContractKind, int ParameterCount, bool ReturnsValue,
    bool HasThis, bool Effect);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LeanCilNativeCallAssumptions(List<LeanCilNativeInterfaceMember> Contracts,
    List<string> InterfaceEffects, List<LeanCilNativeInterfaceSource> Sources);
internal sealed record LeanCilNativeReceipt(int Schema, string AssemblySha256, string IdentitySha256,
    string Theorem, List<string> Axioms, string TheoremAudit, Dictionary<string, string> Inputs,
    string? LibraryKey, List<string>? LibraryModules, string? ExtractionAudit,
    List<LeanCilNativeImport>? Imports = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilNativeImport(int Slot)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilNativeFailure(string Kind, string Message, string? Resource = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilNativeVerification(int Schema, string Result, string? Stage, string Theorem,
    List<LeanCilNativeFailure> Failures)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Additional { get; init; }
}
internal sealed record LeanCilAudit(string Theorem, string Head, int Method, bool Extracted,
    int Line, int Column, List<string> Axioms);
