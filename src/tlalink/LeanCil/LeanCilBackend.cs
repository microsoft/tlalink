using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace TlaLink;

internal static class LeanCilBackend
{
    internal const string Claim = "leancil-compiled-contract";
    internal const string Boundary = "The named theorem holds for the compiled Release CIL entry and its " +
        "reachable managed closure under the recorded contracts and allowed axioms. Source-to-binary provenance, " +
        "CLR/JIT/CPU behavior, caller concurrency, deadlock freedom and liveness are separate obligations.";
    internal static readonly JsonSerializerOptions NativeJson = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    internal static T ReadNative<T>(string path) => JsonSerializer.Deserialize<T>(Files.Read(path), NativeJson)
        ?? throw new InputException(ErrorCode.InvalidCommandOutput, "Empty LeanCIL native output: " + path);

    internal static bool SupportsClosure(LeanCilClosure closure) => closure.Schema switch {
        3 => closure.InterfaceContracts is null && closure.InterfaceAssumptions is null &&
            closure.AssumedCalls is null && closure.CallAssumptions is null,
        4 => closure.InterfaceContracts is [] &&
            closure.InterfaceAssumptions is { Contracts: [], Sources: [] } &&
            closure.AssumedCalls is null && closure.CallAssumptions is null,
        5 => closure.InterfaceContracts is null && closure.InterfaceAssumptions is null &&
            closure.CallAssumptions is { Contracts: [], InterfaceEffects: [], Sources: [] } &&
            closure.AssumedCalls is { } calls && (calls.Count == 0 || closure.ExternalEffects is not null) &&
            calls.All(call => call is not null && call.Effect && call.ContractConstant is null &&
                call.ContractKind == "effect" && call.ParameterCount >= 0 &&
                !string.IsNullOrWhiteSpace(call.Identity) && !string.IsNullOrWhiteSpace(call.Member) &&
                (call.Slot is { } slot ? call.HasThis && slot >= 0 : !call.HasThis)),
        _ => false
    };

    private static Setup.NativeLeanCilPin SourcePin()
    {
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream("TlaLink.native-toolchain.json")!;
        return Setup.NativeToolchainDocument.Read(new StreamReader(stream).ReadToEnd()).leancil;
    }

    internal static List<LeanCilBlocker> Blockers(LeanCilAdmission admission) =>
        admission.Blockers.Select(b => new LeanCilBlocker(b.Id, b.Construct, b.Sites,
            b.Entries.Select(e => new LeanCilBlockerReach(e.Signature, e.Profile,
                e.Chains.Select(chain => chain.Select(index => index >= 0 && index < admission.Methods.Count
                    ? admission.Methods[index] : throw new InputException(ErrorCode.InvalidCommandOutput,
                        "LeanCIL blocker chain has an invalid native method index.")).ToList()).ToList())).ToList())).ToList();

    internal static bool ProofFailure(LeanCilNativeVerification native) =>
        (native.Stage is "proof checking" or "theorem audit" or "kernel replay") &&
        native.Failures.Count > 0 && native.Failures.All(f =>
            f.Kind is "elaboration-error" or "unsolved-goal" or "replay-or-audit-rejected");

    internal static LeanCilAnalysis Load(string config, Dictionary<string, string> pins)
    {
        LeanCilAnalysis analysis = ProjectInputs.Read<LeanCilAnalysis>(config);
        Setup.NativeLeanCilPin pin = SourcePin();
        Files.Pin(pins, config, Files.Hash(config));
        if (analysis.SchemaVersion != Schema.Version || analysis.Kind != "leancil-verify" ||
            string.IsNullOrWhiteSpace(analysis.Name) || analysis.Configuration != "Release" ||
            analysis.TargetFramework != pin.target_framework || analysis.Sources.Count is 0 or > 1000 ||
            analysis.Methods.Count is 0 or > 100 || analysis.Methods.Any(m => m is null) ||
            analysis.ContractImports.Any(i => i is null) ||
            analysis.Sources.Concat(analysis.References).Any(string.IsNullOrWhiteSpace))
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "LeanCIL requires schema 4, kind leancil-verify, " + pin.target_framework +
                " Release, explicit sources and 1..100 methods.");
        if (analysis.Methods.Select(m => m.Binding).Distinct(StringComparer.Ordinal).Count() != analysis.Methods.Count)
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Duplicate LeanCIL method bindings.");
        foreach (LeanCilMethod method in analysis.Methods)
            if (!Markup.IsCorrespondenceId(method.Binding) || string.IsNullOrWhiteSpace(method.CilSignature) ||
                !Regex.IsMatch(method.Theorem, @"\A[A-Za-z_][A-Za-z0-9_.]*\z") ||
                string.IsNullOrWhiteSpace(method.Proof) || method.Imports.Any(string.IsNullOrWhiteSpace) ||
                !Path.GetExtension(method.Proof).Equals(".lean", StringComparison.OrdinalIgnoreCase) ||
                method.Imports.Any(p => !Path.GetExtension(p).Equals(".lean", StringComparison.OrdinalIgnoreCase)) ||
                method.TypeArguments.Any(string.IsNullOrWhiteSpace) ||
                method.Imports.Distinct(FilePaths.Comparer).Count() != method.Imports.Count)
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid LeanCIL method selection.");
        string Resolve(string value) => ProjectInputs.Resolve(config, value);
        if (analysis.FrameworkRevision is { } revision &&
            (!Regex.IsMatch(revision, "\\A[0-9a-f]{40}\\z") || analysis.FrameworkSource == null ||
                !Uri.TryCreate(analysis.FrameworkRepository, UriKind.Absolute, out Uri? repository) ||
                repository.Scheme != Uri.UriSchemeHttps || repository.UserInfo.Length != 0 ||
                repository.Query.Length != 0 || repository.Fragment.Length != 0))
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "A custom LeanCIL framework requires an exact commit, HTTPS repository and explicit source checkout.");
        if (analysis.FrameworkRepository != null && analysis.FrameworkRevision == null)
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "A custom LeanCIL repository requires an exact framework revision.");
        if (analysis.ExternalEffects != null &&
            (analysis.FrameworkSource == null || analysis.FrameworkRevision == null))
            throw new InputException(ErrorCode.InvalidWorkflowInput,
                "External effects require an explicitly selected framework source and revision.");
        if (analysis.Sources.Select(Resolve).Distinct(FilePaths.Comparer).Count() != analysis.Sources.Count ||
            analysis.References.Select(Resolve).Distinct(FilePaths.Comparer).Count() != analysis.References.Count ||
            analysis.Methods.Any(m => m.Imports.Select(Resolve).Distinct(FilePaths.Comparer).Count() != m.Imports.Count))
            throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL source/reference/import paths must be distinct.");
        List<string> inputs = [analysis.Assembly, analysis.CorrespondenceScope,
            .. analysis.Sources, .. analysis.References,
            .. analysis.Methods.SelectMany(m => new[] { m.Proof }.Concat(m.Imports))];
        if (analysis.ExternalEffects != null) inputs.Add(analysis.ExternalEffects);
        foreach (string input in inputs)
        {
            string full = Resolve(input);
            if (!File.Exists(full)) throw new InputException(ErrorCode.InvalidWorkflowInput, "Missing LeanCIL input: " + full);
            Files.Pin(pins, full, Files.Hash(full));
        }
        string pdb = Path.ChangeExtension(Resolve(analysis.Assembly), ".pdb");
        if (File.Exists(pdb)) Files.Pin(pins, pdb, Files.Hash(pdb));
        if (analysis.Methods.Any(m => m.Imports.Count > 0) && analysis.FrameworkSource == null)
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Lean imports require the pinned framework source checkout.");
        if (analysis.FrameworkSource != null)
        {
            string source = Resolve(analysis.FrameworkSource);
            string head = Path.Combine(source, ".git", "HEAD");
            if (!File.Exists(head) ||
                Files.Read(head).Trim() != (analysis.FrameworkRevision ?? SourcePin().commit))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Framework source must be a detached checkout of the pinned revision.");
            Files.Pin(pins, head, Files.Hash(head));
            foreach (string file in Directory.EnumerateFiles(Path.Combine(source, "CIL"), "*.lean", SearchOption.AllDirectories)
                .Concat(new[] { "CIL.lean", "lean-toolchain", "lakefile.toml", "lake-manifest.json" }.Select(p => Path.Combine(source, p))))
                Files.Pin(pins, file, Files.Hash(file));
        }
        foreach (LeanCilImport import in analysis.ContractImports)
        {
            StageEvidence.RequireHash(import.Sha256);
            string path = Resolve(import.Path);
            if (Files.Hash(path) != import.Sha256.ToLowerInvariant())
                throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL contract import SHA256 mismatch: " + path);
            Files.Pin(pins, path, Files.Hash(path));
            if (import.Implementation == null || import.ImplementationSha256 == null ||
                import.InterfaceSha256 == null || string.IsNullOrWhiteSpace(import.Assembly))
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "Imports require an assembly, implementation and independent implementation/interface SHA256 pins.");
            StageEvidence.RequireHash(import.InterfaceSha256);
            if (import.Implementation != null)
            {
                StageEvidence.RequireHash(import.ImplementationSha256!);
                path = Resolve(import.Implementation);
                if (Files.Hash(path) != import.ImplementationSha256!.ToLowerInvariant())
                    throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL implementation SHA256 mismatch: " + path);
                Files.Pin(pins, path, Files.Hash(path));
            }
        }
        foreach (ToolPin tool in Tools(analysis))
        {
            StageEvidence.RequireHash(tool.Sha256);
            if (string.IsNullOrWhiteSpace(tool.Path))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL tools require explicit paths.");
        }
        return analysis;
    }

    private static IEnumerable<ToolPin> Tools(LeanCilAnalysis analysis) =>
        [analysis.Tools.Dotnet, analysis.Tools.Leancil, analysis.Tools.Lean, analysis.Tools.Lake];

    internal static void PinTools(string config, LeanCilAnalysis analysis, Dictionary<string, string> pins)
    {
        foreach (ToolPin tool in Tools(analysis))
        {
            string path = ProjectInputs.Resolve(config, tool.Path);
            if (!File.Exists(path))
                throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "Missing LeanCIL tool: " + path);
            if (Files.Hash(path) != tool.Sha256.ToLowerInvariant())
                throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "LeanCIL tool SHA256 mismatch: " + path);
            Files.Pin(pins, path, Files.Hash(path));
        }
        string distribution = Path.GetDirectoryName(ProjectInputs.Resolve(config, analysis.Tools.Leancil.Path))!;
        foreach (string file in Directory.EnumerateFiles(distribution))
            if (Path.GetExtension(file) is ".dll" or ".json")
                Files.Pin(pins, file, Files.Hash(file));
        string framework = Path.Combine(distribution, "verification");
        if (!Directory.Exists(framework))
            throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "LeanCIL framework distribution is missing.");
        foreach (string file in Directory.EnumerateFiles(framework, "*", SearchOption.AllDirectories)
            .Where(p => !Path.GetRelativePath(framework, p).Split(Path.DirectorySeparatorChar).Contains(".lake") &&
                (Path.GetExtension(p) is ".lean" or ".toml" or ".json" || Path.GetFileName(p) == "lean-toolchain")))
            Files.Pin(pins, file, Files.Hash(file));
        string toolchain = Path.Combine(framework, "lean-toolchain");
        if (Files.Read(toolchain).Trim() != "leanprover/lean4:v" + SourcePin().lean_version)
            throw new InputException(ErrorCode.WorkflowPrerequisiteMissing,
                "LeanCIL requires the tested Lean " + SourcePin().lean_version + " distribution.");
        if (analysis.FrameworkSource != null)
        {
            string source = ProjectInputs.Resolve(config, analysis.FrameworkSource);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(framework, "CIL"), "*.lean", SearchOption.AllDirectories)
                .Append(Path.Combine(framework, "CIL.lean")))
                if (Files.Hash(file) != Files.Hash(Path.Combine(source, Path.GetRelativePath(framework, file))))
                    throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "Framework source differs from the selected verifier distribution.");
        }
    }

    internal static List<(BindAnnotation Binding, int Token)> Bindings(string config, LeanCilAnalysis analysis,
        CompilerProfile compiler, Dictionary<string, string> pins)
    {
        CSharpScope source = CSharpScope.Parse(analysis.Sources.Select(s => ProjectInputs.Resolve(config, s)).ToList(),
            compiler.References, compiler.Defines, includeFrameworkReferences: compiler.IncludeFrameworkReferences,
            languageVersion: compiler.LanguageVersion, annotations: false,
            assemblyName: compiler.AssemblyName, publicKey: compiler.PublicKey);
        source.RequireCompilable();
        foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(ProjectInputs.Resolve(config, analysis.CorrespondenceScope), pins);
        List<(BindAnnotation, int)> result = [];
        foreach (LeanCilMethod method in analysis.Methods)
        {
            string proof = ProjectInputs.Resolve(config, method.Proof);
            if (!scope.Targets.Any(t => t.Id == Markup.Name(method.Binding).Alias &&
                t.Language == "lean" && t.Inputs.Contains(proof, FilePaths.Comparer)))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL proof must belong to its explicit lean scope target.");
            List<BindAnnotation> matches = FormalCorrespondence.Comments(Files.Read(proof), true, lean: true)
                .SelectMany(c => Markup.Parse(c.Content, c.Start, c.End))
                .Select(a => a.Declaration).OfType<BindAnnotation>()
                .Where(b => b.Id == method.Binding).ToList();
            if (matches is not [BindAnnotation { Source: { Syntax: null, Tokens: null } } binding])
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "LeanCIL needs exactly one proof-owned binding with a whole-method source selector: " + method.Binding);
            ISymbol[] symbols = DocumentationCommentId.GetSymbolsForDeclarationId(binding.Source!.Symbol, source.Compilation)
                .Distinct(SymbolEqualityComparer.Default).ToArray();
            if (symbols is not [IMethodSymbol selected])
                throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL source method must resolve uniquely: " + binding.Source.Symbol);
            int arguments = selected.Arity;
            for (INamedTypeSymbol? owner = selected.ContainingType; owner != null; owner = owner.ContainingType)
                arguments += owner.Arity;
            if (method.TypeArguments.Count != arguments)
                throw new InputException(ErrorCode.InvalidWorkflowInput, "LeanCIL requires explicit concrete type arguments for every generic parameter.");
            _ = SourcePreparation.CSharpTarget(source.Compilation, null, binding.Source);
            result.Add((binding, LeanCilMetadata.Token(ProjectInputs.Resolve(config, analysis.Assembly), selected)));
        }
        return result;
    }

    internal static LeanCilResult Check(string config, string output, int timeout, CompilerProfile compiler)
    {
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        LeanCilAnalysis analysis = Load(config, pins);
        var bindings = Bindings(config, analysis, compiler, pins);
        Directory.CreateDirectory(output);
        List<LeanCilMethodResult> methods = [];
        List<Issue> issues = [];
        string bridge = Path.Combine(AppContext.BaseDirectory, "LeanCilBridge.lean");
        Files.Pin(pins, bridge, Files.Hash(bridge));
        Program.PinTool(pins);
        try { PinTools(config, analysis, pins); }
        catch (InputException error) when (error.Code == ErrorCode.WorkflowPrerequisiteMissing)
        {
            issues.Add(new(ErrorCode.WorkflowPrerequisiteMissing, error.Message));
            Files.WriteNew(Path.Combine(output, "prerequisite.json"), new CommandFailure(
                Schema.Version, "command-error", "leancil", "incomplete", issues));
            return Finish();
        }
        Stopwatch deadline = Stopwatch.StartNew();
        for (int index = 0; index < analysis.Methods.Count; index++)
        {
            LeanCilMethod method = analysis.Methods[index];
            Stopwatch clock = Stopwatch.StartNew();
            string directory = Path.Combine(output, "method-" + index.ToString("D3"));
            Directory.CreateDirectory(directory);
            string assemblyDirectory = Directory.CreateDirectory(Path.Combine(directory, "assembly")).FullName;
            string assemblyInput = ProjectInputs.Resolve(config, analysis.Assembly);
            string stagedAssembly = Path.Combine(assemblyDirectory, Path.GetFileName(assemblyInput));
            File.Copy(assemblyInput, stagedAssembly);
            string pdb = Path.ChangeExtension(assemblyInput, ".pdb");
            if (pins.ContainsKey(pdb)) File.Copy(pdb, Path.ChangeExtension(stagedAssembly, ".pdb"));
            string status = "incomplete";
            string? reason = null;
            List<LeanCilBlocker> blockers = [];
            string? closureHash = null, extractedHash = null, libraryKey = null;
            List<string> modules = [], axioms = [];
            try
            {
                File.WriteAllText(Path.Combine(directory, "request.json"), JsonSerializer.Serialize(
                    new LeanCilRequest([new(method.CilSignature, "scalar", method.TypeArguments)]), NativeJson));
                List<string> flags = Flags(config, analysis);
                Invoke(["blockers", stagedAssembly, "--manifest",
                    Path.Combine(directory, "request.json"), "--output", Path.Combine(directory, "blockers.json"), .. flags], "blockers");
                LeanCilAdmission admission = ReadNative<LeanCilAdmission>(Path.Combine(directory, "blockers.json"));
                if (admission.Schema != 2 || admission.Entries is not [LeanCilAdmissionEntry entry] ||
                    admission.AssemblySha256 != pins[ProjectInputs.Resolve(config, analysis.Assembly)] ||
                    admission.ExternalEffectsSha256 != (analysis.ExternalEffects == null ? null :
                        pins[ProjectInputs.Resolve(config, analysis.ExternalEffects)]) ||
                    entry.Signature != method.CilSignature || !entry.TypeArguments.SequenceEqual(method.TypeArguments))
                    throw new InputException(ErrorCode.InvalidCommandOutput, "Invalid LeanCIL admission report.");
                blockers = Blockers(admission);
                if (entry.Status != "admitted")
                {
                    reason = entry.Reason ?? string.Join("; ", blockers.Select(b => b.Construct));
                    issues.Add(new(ErrorCode.WorkflowPrerequisiteMissing, method.Binding + ": " + reason));
                }
                else
                {
                    string extracted = Path.Combine(directory, "extracted");
                    Invoke(["extract", stagedAssembly, method.CilSignature, extracted,
                        .. method.TypeArguments.SelectMany(t => new[] { "--type-argument", t }), .. flags], "extract");
                    string identity = Path.Combine(extracted, "identity.json");
                    LeanCilClosure closure = ReadNative<LeanCilClosure>(identity);
                    closureHash = Files.Hash(identity);
                    extractedHash = Files.Hash(Path.Combine(extracted, "Extracted.lean"));
                    if (!SupportsClosure(closure))
                        throw new InputException(ErrorCode.InvalidCommandOutput,
                            "Unsupported LeanCIL closure schema or unaudited interface assumptions.");
                    if (closure.Methods.Count == 0 || closure.Methods[0].Token != bindings[index].Token ||
                        closure.ExternalEffects?.Sha256 != (analysis.ExternalEffects == null ? null :
                            pins[ProjectInputs.Resolve(config, analysis.ExternalEffects)]) ||
                        closure.AssemblySha256 != admission.AssemblySha256 || closure.GeneratedSha256 != extractedHash ||
                        !closure.EntryTypeArguments.SequenceEqual(method.TypeArguments))
                        throw new InputException(ErrorCode.InvalidCommandOutput, "Extracted entry differs from its source/binary selection.");
                    string proof = ProjectInputs.Resolve(config, method.Proof);
                    string staged = Path.Combine(directory, "Proof.lean");
                    foreach (string import in method.Imports)
                    {
                        string input = ProjectInputs.Resolve(config, import);
                        string relative = Path.GetRelativePath(Path.GetDirectoryName(proof)!, input);
                        string destination = ProjectAcceptance.SafePath(directory, relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        File.Copy(input, destination);
                    }
                    string audit = AuditPath(directory);
                    Directory.CreateDirectory(Path.GetDirectoryName(audit)!);
                    string helper = Files.Read(bridge).Replace("__THEOREM__", method.Theorem, StringComparison.Ordinal)
                        .Replace("__AUDIT__", audit.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal);
                    File.WriteAllText(staged, Files.Read(proof) + "\n" + helper);
                    List<string> verifyArguments = ["verify", extracted, "--proof", staged, "--theorem", method.Theorem,
                        "--fresh", "--format", "json"];
                    if (method.Imports.Count > 0)
                    {
                        List<string> roots = ["Proof"];
                        foreach (string import in method.Imports)
                        {
                            string relative = Path.GetRelativePath(Path.GetDirectoryName(proof)!,
                                ProjectInputs.Resolve(config, import));
                            string module = Path.ChangeExtension(relative, null).Replace(Path.DirectorySeparatorChar, '.');
                            if (!Regex.IsMatch(module, @"\A[A-Za-z_][A-Za-z0-9_.]*\z"))
                                throw new InputException(ErrorCode.InvalidWorkflowInput, "Invalid declared Lean import module: " + relative);
                            roots.Add(module);
                        }
                        string framework = Path.Combine(Path.GetDirectoryName(
                            ProjectInputs.Resolve(config, analysis.Tools.Leancil.Path))!, "verification");
                        Setup.NativeLeanCilPin sourcePin = SourcePin();
                        string revision = analysis.FrameworkRevision ?? sourcePin.commit;
                        string repository = analysis.FrameworkRepository ?? sourcePin.repository;
                        string package = Path.Combine(directory, ".lake", "packages", "leancil");
                        string git = ProjectWorkflow.Executable("git");
                        ProjectWorkflow.Invoke(git, ["clone", "--no-local", "--depth", "1", "--single-branch", "--no-tags", "--no-checkout",
                            ProjectInputs.Resolve(config, analysis.FrameworkSource!), package],
                            directory, Remaining(), "framework-copy");
                        ProjectWorkflow.Invoke(git, ["-C", package, "checkout", "--detach", revision],
                            directory, Remaining(), "framework-checkout");
                        ProjectWorkflow.Invoke(git, ["-C", package, "remote", "set-url", "origin", repository],
                            directory, Remaining(), "framework-origin");
                        File.WriteAllText(Path.Combine(directory, "lakefile.toml"),
                            "name = \"tlalink_leancil_proof\"\n[[require]]\nname = \"leancil\"\ngit = " +
                            JsonSerializer.Serialize(repository) + "\nrev = " + JsonSerializer.Serialize(revision) +
                            "\n[[lean_lib]]\nname = \"TlaLinkLeanCilProof\"\nroots = " + JsonSerializer.Serialize(roots) + "\n");
                        File.WriteAllText(Path.Combine(directory, "lean-toolchain"), Files.Read(Path.Combine(framework, "lean-toolchain")));
                        File.WriteAllText(Path.Combine(directory, "lake-manifest.json"), JsonSerializer.Serialize(
                            new LeanCilLakeManifest("1.2.0", ".lake/packages",
                                [new("git", "leancil", "", false, "lakefile.toml", "lake-manifest.json",
                                    repository, revision, revision, ".")],
                                "tlalink_leancil_proof", ".lake", false), NativeJson));
                        verifyArguments.AddRange(["--proof-root", directory]);
                    }
                    var verified = Invoke(verifyArguments, "verify");
                    File.WriteAllText(Path.Combine(directory, "verify.json"), verified.Text);
                    LeanCilNativeVerification native = ReadNative<LeanCilNativeVerification>(Path.Combine(directory, "verify.json"));
                    if (native.Schema != 2 || native.Theorem != method.Theorem || native.Result is not ("verified" or "failed"))
                        throw new InputException(ErrorCode.InvalidCommandOutput, "Unrecognized LeanCIL verification output.");
                    if (verified.ExitCode != 0 || native.Result != "verified")
                    {
                        bool proofFailure = ProofFailure(native);
                        status = proofFailure ? "rejected" : "incomplete";
                        reason = "LeanCIL stopped at " + native.Stage + ": " +
                            string.Join("; ", native.Failures.Select(f => f.Message));
                        issues.Add(new(proofFailure ? ErrorCode.WorkflowStageFailed : ErrorCode.WorkflowPrerequisiteMissing,
                            method.Binding + ": " + reason));
                    }
                    else
                    {
                        LeanCilNativeReceipt receipt = ReadNative<LeanCilNativeReceipt>(Path.Combine(extracted, "verified.json"));
                        LeanCilAudit checkedTheorem = ReadNative<LeanCilAudit>(audit);
                        List<Issue> auditIssues = LeanCilAxiomAudit.Validate(method, receipt, checkedTheorem,
                            Files.Read(proof), closureHash, admission.AssemblySha256,
                            analysis.ExternalEffects != null);
                        issues.AddRange(auditIssues);
                        status = auditIssues.Count == 0 ? "passed" : "rejected";
                        axioms = checkedTheorem.Axioms;
                        libraryKey = receipt.LibraryKey;
                        modules = receipt.LibraryModules ?? [];
                        if (status == "passed") reason = null;
                    }
                }
            }
            catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or
                JsonException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                reason = error.Message;
                issues.Add(new(ErrorCode.WorkflowPrerequisiteMissing, method.Binding + ": " + reason));
            }
            finally
            {
                RemovePackageLinks(Path.Combine(directory, ".lake"));
                NormalizeCopiedGitFiles(Path.Combine(directory, ".lake", "packages", "leancil", ".git"));
            }
            methods.Add(new(method.Binding, bindings[index].Binding.Source!.Symbol, method.CilSignature,
                method.TypeArguments, ProjectInputs.Resolve(config, method.Proof), method.Theorem, status, reason,
                blockers, closureHash, extractedHash, libraryKey, modules, axioms, clock.Elapsed.TotalMilliseconds));

            (int ExitCode, string Text) Invoke(List<string> arguments, string label)
            {
                string dotnet = ProjectInputs.Resolve(config, analysis.Tools.Dotnet.Path);
                string lean = ProjectInputs.Resolve(config, analysis.Tools.Lean.Path);
                string lake = ProjectInputs.Resolve(config, analysis.Tools.Lake.Path);
                Dictionary<string, string> environment = new() {
                    ["DOTNET_ROOT"] = Path.GetDirectoryName(dotnet)!,
                    ["PATH"] = string.Join(Path.PathSeparator, Path.GetDirectoryName(lean), Path.GetDirectoryName(lake),
                        Path.GetDirectoryName(dotnet), Environment.GetEnvironmentVariable("PATH"))
                };
                return ProjectWorkflow.Invoke(dotnet,
                    [ProjectInputs.Resolve(config, analysis.Tools.Leancil.Path), .. arguments],
                    directory, Remaining(), label, allowFailure: true, environment: environment);
            }
        }
        return Finish();

        int Remaining()
        {
            int remaining = timeout - (int)Math.Ceiling(deadline.Elapsed.TotalSeconds);
            return remaining > 0 ? remaining : throw new TimeoutException("LeanCIL stage deadline exceeded.");
        }

        LeanCilResult Finish() => new(Schema.Version, "leancil-result",
            methods.Count != analysis.Methods.Count || methods.Any(m => m.Status == "incomplete") ? "incomplete" :
                methods.Any(m => m.Status == "rejected") ? "rejected" : "passed",
            methods.Count == analysis.Methods.Count && methods.All(m => m.Status == "passed") ? Claim : "not-established",
            config, Files.Hash(config), timeout, compiler, methods, pins, StageEvidence.Seal(output, pins), issues, Boundary);
    }

    private static List<string> Flags(string config, LeanCilAnalysis analysis)
    {
        List<string> flags = [];
        foreach (string reference in analysis.References)
            flags.AddRange(["--reference", ProjectInputs.Resolve(config, reference)]);
        if (analysis.ExternalEffects != null)
            flags.AddRange(["--external-effects", ProjectInputs.Resolve(config, analysis.ExternalEffects)]);
        foreach (LeanCilImport import in analysis.ContractImports)
        {
            flags.AddRange(["--import", ProjectInputs.Resolve(config, import.Path)]);
            if (import.Implementation != null)
                flags.AddRange(["--import-implementation", import.Assembly + "=" + ProjectInputs.Resolve(config, import.Implementation),
                    "--import-sha256", import.Assembly + "=" + import.ImplementationSha256,
                    "--import-interface-sha256", import.Assembly + "=" + import.InterfaceSha256]);
        }
        return flags;
    }

    private static void RemovePackageLinks(string directory)
    {
        if (!Directory.Exists(directory)) return;
        DirectoryInfo root = new(directory);
        if (root.LinkTarget != null) { root.Delete(); return; }
        Queue<DirectoryInfo> pending = new();
        pending.Enqueue(root);
        while (pending.TryDequeue(out DirectoryInfo? current))
            foreach (FileSystemInfo entry in current.EnumerateFileSystemInfos())
                if (entry.LinkTarget != null) entry.Delete();
                else if (entry is DirectoryInfo child) pending.Enqueue(child);
    }

    internal static string AuditPath(string directory) => Path.Combine(directory, ".work", "audit.json");

    private static void NormalizeCopiedGitFiles(string directory)
    {
        if (!Directory.Exists(directory)) return;
        EnumerationOptions options = new() {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
        };
        foreach (string file in Directory.EnumerateFiles(directory, "*", options))
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
    }
}
