namespace TlaLink;

internal sealed record NativeLinkIndex(List<NativeDeclarationSpan> Spans,
    List<FormalLinkDeclaration> Declarations, List<Issue> Diagnostics)
{
    internal static NativeLinkIndex Load(IEnumerable<FormalTarget> targets, CliOptions options,
        string work, Dictionary<string, string> pins, IReadOnlyList<string>? modulePath = null,
        string? scopePath = null)
    {
        List<NativeDeclarationSpan> spans = [];
        List<FormalLinkDeclaration> declarations = [];
        List<Issue> diagnostics = [];
        foreach (var group in targets.GroupBy(t => t.Language, StringComparer.Ordinal))
        {
            List<string> inputs = group.SelectMany(t => t.Inputs).Distinct(FilePaths.Comparer).ToList();
            if (group.Key == "tla")
            {
                string jar = FilePaths.Full(options.Required("jar"));
                Files.Pin(pins, jar, Files.Hash(jar));
                ModelScope model = ModelScope.Load(inputs, jar, options.Timeout, modulePath: modulePath);
                diagnostics.AddRange(model.Diagnostics);
                foreach (var pin in model.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
                declarations.AddRange(model.Declarations);
                foreach (TlaDocument document in model.Documents)
                    spans.AddRange(document.Endpoints.Select(e => new NativeDeclarationSpan(
                        new(e.Name, e.Scope, e.Kind, new(document.Path, e.Line, e.EndLine, e.Column),
                            document.Text[e.Start..e.End]), e.Start, e.End, e.Arity)));
            }
            else if (group.Key == "veil")
            {
                VeilBackend.PinTools(pins, options.Timeout);
                foreach (var roots in group.GroupBy(t => t.Inputs[0], FilePaths.Comparer))
                {
                    if (roots.Any(t => !t.Inputs.Skip(1).SequenceEqual(roots.First().Inputs.Skip(1), FilePaths.Comparer)))
                        throw new InputException(ErrorCode.InvalidAnnotation,
                            "One Veil model root cannot select different imported module lists.");
                    FormalTarget target = roots.First();
                    string input = target.Inputs[0];
                    string veilWork = Path.Combine(work, "veil-" + spans.Count);
                    List<string> kindNames = [];
                    if (scopePath != null)
                    {
                        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(scopePath, pins);
                        string baseDirectory = Path.GetDirectoryName(scopePath)!;
                        List<string> ids = (scope.Synchronization?.Primitives ?? []).Select(p =>
                            Primitives.Load(FilePaths.Full(p, baseDirectory), pins).Id).ToList();
                        _ = VeilPrimitiveKinds.Prepare(scopePath, ids, veilWork, pins, target.Inputs.Skip(1));
                        if (ids.Count > 0)
                            kindNames = Primitives.SelectVeilScope(scopePath, ids)
                                .Select(p => Path.GetFileNameWithoutExtension(p.Module)).ToList();
                    }
                    else if (target.Inputs.Count > 1)
                        throw new InputException(ErrorCode.InvalidAnnotation, "Veil imports need their declaring scope.");
                    NativeLinkIndex index = VeilBackend.Index(input, veilWork, options.Timeout, pins);
                    if (VeilPrimitiveInstances.Parse(input, Files.ReadPinned(input, pins), index.Spans)
                        .Any(i => !kindNames.Contains(i.Instance.KindInstance, StringComparer.Ordinal)))
                        throw new InputException(ErrorCode.InvalidAttachment,
                            "Veil instance annotations require a primitive kind selected by their scope.");
                    spans.AddRange(index.Spans);
                    declarations.AddRange(index.Declarations);
                }
            }
            else if (group.Key == "dafny")
            {
                string directory = Path.Combine(work, "dafny");
                Directory.CreateDirectory(directory);
                DafnyEvidenceState evidence = new();
                DafnyBackend backend = new(options.Required("dafny"), directory, options.Timeout, evidence);
                backend.Initialize();
                DafnyIndexResult index = backend.Index(inputs);
                declarations.AddRange(FormalCorrespondence.Dafny(index.Declarations, evidence.Fingerprints));
                spans.AddRange(index.Declarations.Select(d => new NativeDeclarationSpan(
                    new(d.Name, d.Module, d.Kind, new(d.Path, d.Line, d.EndLine, d.Column), ""), d.Start, d.End)));
                foreach (var pin in evidence.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
            }
            else if (group.Key == "lean")
                throw new InputException(ErrorCode.WorkflowPrerequisiteMissing,
                    "Plain Lean theorem endpoints are checked by leancil check, not the model navigation frontends.");
            else
            {
                string home = PProcess.PinCompiler(FilePaths.Full(options.Required("p")), pins);
                List<PDeclaration> index = PFrontend.Index(home, inputs, Path.Combine(work, "p"), options.Timeout, pins);
                declarations.AddRange(FormalCorrespondence.P(index, pins));
                spans.AddRange(index.Select(d => new NativeDeclarationSpan(
                    new(d.Name, "", d.Kind, new(d.Path, d.Line, d.EndLine, d.Column), ""), d.Start, d.End)));
            }
        }
        return new(spans, declarations, diagnostics);
    }
}
