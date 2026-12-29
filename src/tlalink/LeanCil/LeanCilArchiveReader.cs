using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace TlaLink;

internal static class LeanCilArchiveReader
{
    internal static List<Issue> Validate(LeanCilResult result, string directory, bool current)
    {
        try { return ValidateCore(result, directory, current); }
        catch (Exception error) when (error is InputException or JsonException or IOException or
            UnauthorizedAccessException or BadImageFormatException or KeyNotFoundException)
        {
            return [new(ErrorCode.WorkflowStageInconsistent, "Invalid archived LeanCIL evidence: " + error.Message)];
        }
    }

    private static List<Issue> ValidateCore(LeanCilResult result, string directory, bool current)
    {
        List<Issue> issues = [];
        void Error(string message) => issues.Add(new(ErrorCode.WorkflowStageInconsistent, message));
        string Input(string path)
        {
            if (!result.Fingerprints.TryGetValue(path, out string? hash))
                throw new InputException(ErrorCode.WorkflowStageInconsistent, "Missing LeanCIL input pin: " + path);
            return StageEvidence.Archived(directory, hash);
        }
        LeanCilAnalysis config = ProjectInputs.Read<LeanCilAnalysis>(Input(result.Config));
        if (result.SchemaVersion != Schema.Version || result.Kind != "leancil-result" ||
            config.Kind != "leancil-verify" || config.SchemaVersion != Schema.Version ||
            result.ConfigSha256 != result.Fingerprints.GetValueOrDefault(result.Config))
            Error("LeanCIL config identity differs from its archived input.");
        if (result.Methods.Count != config.Methods.Count)
        {
            if (result.Methods.Count != 0 || result.Status != "incomplete" ||
                !result.Artifacts.ContainsKey("prerequisite.json"))
                Error("LeanCIL result must account for every selected method.");
            return issues;
        }
        string Resolve(string path) => ProjectInputs.Resolve(result.Config, path);
        string assemblyHash = result.Fingerprints[Resolve(config.Assembly)];
        List<string> references = JsonSerializer.Deserialize<List<string>>(
            result.Fingerprints["tool:csharp-references"], Files.Json)
            ?? throw new InputException(ErrorCode.WorkflowStageInconsistent, "Missing archived compiler references.");
        CSharpScope source = CSharpScope.Parse(config.Sources.Select(s => Input(Resolve(s))).ToList(),
            references.Select(Input), result.Compiler.Defines, includeFrameworkReferences: false,
            languageVersion: result.Compiler.LanguageVersion, annotations: false,
            assemblyName: result.Compiler.AssemblyName, publicKey: result.Compiler.PublicKey);
        source.RequireCompilable();
        foreach (LeanCilImport import in config.ContractImports)
            if (result.Fingerprints.GetValueOrDefault(Resolve(import.Path)) != import.Sha256.ToLowerInvariant() ||
                import.Implementation != null &&
                    result.Fingerprints.GetValueOrDefault(Resolve(import.Implementation)) != import.ImplementationSha256?.ToLowerInvariant())
                Error("Archived LeanCIL import differs from its declared pin.");
        var scope = CorrespondenceEvidence.Scope(Resolve(config.CorrespondenceScope), p => Files.Read(Input(p)));
        List<FormalLinkDeclaration> formal = [];
        for (int index = 0; index < config.Methods.Count; index++)
        {
            LeanCilMethod method = config.Methods[index];
            LeanCilMethodResult recorded = result.Methods[index];
            string work = Path.Combine(directory, "method-" + index.ToString("D3"));
            string proof = Resolve(method.Proof);
            if (recorded.BindingId != method.Binding || recorded.CilSignature != method.CilSignature ||
                recorded.Theorem != method.Theorem || !recorded.TypeArguments.SequenceEqual(method.TypeArguments) ||
                !FilePaths.Comparer.Equals(recorded.Proof, proof))
                Error("LeanCIL method differs from the archived selection.");
            List<BindAnnotation> annotations = FormalCorrespondence.Comments(Files.Read(Input(proof)), true, lean: true)
                .SelectMany(c => Markup.Parse(c.Content, c.Start, c.End)).Select(a => a.Declaration)
                .OfType<BindAnnotation>().Where(b => b.Id == method.Binding).ToList();
            if (annotations is not [BindAnnotation { Source: not null } binding] ||
                binding.Source.Symbol != recorded.RoslynSymbol ||
                !scope.Targets.Any(t => t.Id == Markup.Name(method.Binding).Alias && t.Language == "lean" &&
                    t.Inputs.Any(p => FilePaths.Comparer.Equals(
                        ProjectInputs.Resolve(Resolve(config.CorrespondenceScope), p), proof))))
            {
                Error("Archived LeanCIL proof binding is missing, ambiguous or outside its target.");
                continue;
            }
            formal.Add(new(binding, new(method.Theorem, "", "theorem", new(proof, 1, 1), ""), 0));
            string admissionFile = Path.Combine(work, "blockers.json");
            if (!File.Exists(admissionFile))
            {
                if (recorded.Status != "incomplete") Error("Complete LeanCIL methods need native admission evidence.");
                continue;
            }
            LeanCilAdmission admission = LeanCilBackend.ReadNative<LeanCilAdmission>(admissionFile);
            if (admission.Schema != 2 || admission.AssemblySha256 != assemblyHash ||
                admission.ExternalEffectsSha256 != (config.ExternalEffects == null ? null :
                    result.Fingerprints.GetValueOrDefault(Resolve(config.ExternalEffects))) ||
                admission.Entries is not [LeanCilAdmissionEntry entry] || entry.Signature != method.CilSignature ||
                !entry.TypeArguments.SequenceEqual(method.TypeArguments) ||
                Schema.Hash(LeanCilBackend.Blockers(admission)) != Schema.Hash(recorded.Blockers))
            {
                Error("Archived LeanCIL admission differs from the selected method.");
                continue;
            }
            if (entry.Status != "admitted")
            {
                if (recorded.Status != "incomplete") Error("Blocked or unchecked CIL cannot have a complete outcome.");
                continue;
            }
            string extraction = Path.Combine(work, "extracted");
            string identity = Path.Combine(extraction, "identity.json");
            if (!File.Exists(identity))
            {
                if (recorded.Status != "incomplete") Error("Complete LeanCIL methods need an extracted closure.");
                continue;
            }
            LeanCilClosure closure = LeanCilBackend.ReadNative<LeanCilClosure>(identity);
            if (!LeanCilBackend.SupportsClosure(closure) || closure.AssemblySha256 != assemblyHash ||
                closure.ExternalEffects?.Sha256 != (config.ExternalEffects == null ? null :
                    result.Fingerprints.GetValueOrDefault(Resolve(config.ExternalEffects))) ||
                Files.Hash(identity) != recorded.ClosureSha256 ||
                Files.Hash(Path.Combine(extraction, "Extracted.lean")) != recorded.ExtractedLeanSha256 ||
                closure.GeneratedSha256 != recorded.ExtractedLeanSha256 ||
                !closure.EntryTypeArguments.SequenceEqual(method.TypeArguments))
                Error("Archived LeanCIL closure or generated program differs from its receipt.");
            ISymbol[] selected = DocumentationCommentId.GetSymbolsForDeclarationId(binding.Source.Symbol, source.Compilation)
                .Distinct(SymbolEqualityComparer.Default).ToArray();
            if (selected is not [IMethodSymbol sourceMethod] || closure.Methods.Count == 0 ||
                LeanCilMetadata.Token(Input(Resolve(config.Assembly)), sourceMethod) != closure.Methods[0].Token)
                Error("Archived extracted entry does not match the source method's compiled signature.");
            string verification = Path.Combine(work, "verify.json");
            if (!File.Exists(verification))
            {
                if (recorded.Status != "incomplete") Error("Complete LeanCIL methods need native verification evidence.");
                continue;
            }
            LeanCilNativeVerification native = LeanCilBackend.ReadNative<LeanCilNativeVerification>(verification);
            if (native.Schema != 2 || native.Theorem != method.Theorem)
                Error("Archived native verification differs from the selected theorem.");
            if (native.Result == "verified")
            {
                LeanCilNativeReceipt receipt = LeanCilBackend.ReadNative<LeanCilNativeReceipt>(Path.Combine(extraction, "verified.json"));
                LeanCilAudit audit = LeanCilBackend.ReadNative<LeanCilAudit>(LeanCilBackend.AuditPath(work));
                List<Issue> audited = LeanCilAxiomAudit.Validate(method, receipt, audit, Files.Read(Input(proof)),
                    Files.Hash(identity), assemblyHash, config.ExternalEffects != null);
                if (recorded.Status != (audited.Count == 0 ? "passed" : "rejected") ||
                    receipt.LibraryKey != recorded.LibraryKey ||
                    !(receipt.LibraryModules ?? []).SequenceEqual(recorded.LibraryModules) ||
                    !audit.Axioms.SequenceEqual(recorded.Axioms))
                    Error("LeanCIL outcome or proof audit differs from native evidence.");
            }
            else if (native.Result != "failed" || recorded.Status !=
                (LeanCilBackend.ProofFailure(native) ? "rejected" : "incomplete"))
                Error("LeanCIL outcome differs from its native failure stage.");
        }
        var bindings = CorrespondenceEvidence.Bindings(config.Sources.Select(Resolve),
            config.Methods.Select(m => m.Binding), result.Fingerprints, p => Files.Read(Input(p)), formal,
            hash => StageEvidence.Archived(directory, hash));
        if (bindings.Count != config.Methods.Count) Error("Archived source selectors do not resolve uniquely.");
        string status = result.Methods.Any(m => m.Status == "incomplete") ? "incomplete" :
            result.Methods.Any(m => m.Status == "rejected") ? "rejected" : "passed";
        if (result.Status != status || result.Claim != (status == "passed" ? LeanCilBackend.Claim : "not-established"))
            Error("LeanCIL aggregate outcome or claim differs from its methods.");
        return issues;
    }
}
