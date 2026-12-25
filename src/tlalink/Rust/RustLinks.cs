namespace TlaLink;

public sealed record RustLinkAnalysis(int SchemaVersion, string Kind, string SourceAnalysis, string Scope, string Target);
public sealed record RustResolvedLink(string Id, RustSourceSymbol Source, Endpoint Model, int Arity,
    List<CaptureAnnotation> Captures);
public sealed record RustLinksResult(int SchemaVersion, string Kind, string Status, string Language,
    List<RustResolvedLink> Links, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary)
    : IAnalysisResult, IArtifactEvidence;
public sealed record RustLinkEditResult(int SchemaVersion, string Kind, string Status, string Binding,
    RustSourceSymbol Source, LinkEdit Edit, string Boundary);

public static class RustLinks
{
    public const string Boundary = "Native Rust declaration IDs and authoritative formal endpoints resolve under pinned inputs. " +
        "Resolution and inspection do not prove source/model correspondence, capture fidelity, atomicity or refinement.";

    internal static List<RustResolvedLink> Resolve(RustSourceResult source, List<FormalLinkDeclaration> declarations,
        FormalTarget target)
    {
        if (source.Native.Status != "ready")
            throw Invalid("Rust links require a complete source-context inventory.");
        List<FormalLinkDeclaration> selected = declarations.Where(d => Markup.Name(d.Binding.Id).Alias == target.Id).ToList();
        if (!selected.Select(d => d.Binding.Id).Order(StringComparer.Ordinal)
            .SequenceEqual(target.RequiredBindings!.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            throw Invalid("Rust formal endpoints must exactly match required_bindings.");
        List<RustResolvedLink> result = [];
        foreach (FormalLinkDeclaration declaration in selected)
        {
            if (declaration.Binding.Source is not { } selector || selector.Syntax != null ||
                selector.Tokens != null || selector.Match != 1 || selector.ExpectedMatches != 1 ||
                declaration.Exclusions is { Count: > 0 })
                throw Invalid("Structured Rust links require one native declaration selector; statement selectors/exclusions are unsupported.");
            List<RustSourceSymbol> matches = source.Native.Symbols.Where(s => s.Id == selector.Symbol).ToList();
            if (matches.Count != 1) throw Invalid("Expected one native Rust declaration for " + declaration.Binding.Id + ".");
            result.Add(new(declaration.Binding.Id, matches.Single(), declaration.Endpoint, declaration.Arity,
                declaration.Captures ?? []));
        }
        return result;
    }

    public static int Run(CliOptions options)
    {
        string path = FilePaths.Full(options.Required("config"));
        RustLinkAnalysis analysis = ProjectInputs.Read<RustLinkAnalysis>(path);
        if (analysis.SchemaVersion != Schema.Version || analysis.Kind != "rust-link-analysis")
            throw Invalid("Expected schema-4 rust-link-analysis.");
        string output = FilePaths.Full(options.Required("output"));
        if (Directory.Exists(output) || File.Exists(output)) throw Invalid("Rust link inspection output must be new.");
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        string sourcePath = ProjectInputs.Resolve(path, analysis.SourceAnalysis);
        string scopePath = ProjectInputs.Resolve(path, analysis.Scope);
        CorrespondenceConfiguration scope = CorrespondenceInputs.Load(scopePath, pins);
        FormalTarget target = scope.Targets.SingleOrDefault(t => t.Id == analysis.Target && t.Language is "tla" or "veil")
            ?? throw Invalid("Rust links require an explicit TLA+ or Veil target.");
        Directory.CreateDirectory(output);
        RustSourceResult source = RustSource.Check(sourcePath, Path.Combine(output, "source"), options.Timeout);
        foreach (var pin in source.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        List<FormalLinkDeclaration> declarations;
        if (target.Language == "tla")
        {
            ModelScope model = ModelScope.Load(target.Inputs, FilePaths.Full(options.Required("jar")), options.Timeout,
                implementationLanguage: ImplementationLanguage.Rust);
            if (model.Diagnostics.Any(d => d.Severity == "error")) throw Invalid("TLA+ endpoint resolution failed.");
            declarations = model.Declarations;
            foreach (var pin in model.Fingerprints) Files.Pin(pins, pin.Key, pin.Value);
        }
        else
        {
            VeilBackend.PinTools(pins, options.Timeout);
            declarations = VeilBackend.Index(target.Inputs[0], Path.Combine(output, "model"), options.Timeout, pins,
                ImplementationLanguage.Rust).Declarations;
        }
        Files.Pin(pins, path, Files.Hash(path));
        if (options.Has("binding") || options.Has("symbol"))
        {
            if (source.Native.Status != "ready") throw Invalid("Rust link edits require a complete source inventory.");
            string id = options.Required("binding"), symbolId = options.Required("symbol");
            FormalLinkDeclaration declaration = declarations.SingleOrDefault(d => d.Binding.Id == id)
                ?? throw Invalid("Rust link edits currently update existing model-owned bindings.");
            RustSourceSymbol symbol = source.Native.Symbols.SingleOrDefault(s => s.Id == symbolId)
                ?? throw Invalid("Rust source selector does not resolve to one native declaration.");
            string model = declaration.Endpoint.Location.Path;
            string text = Files.ReadPinned(model, pins);
            var comments = Links.Comments(text, target.Language).Where(c => Markup.Parse(c.Content, c.Start, c.End)
                .Any(a => a.Declaration is BindAnnotation binding && binding.Id == id)).ToList();
            if (comments.Count != 1) throw Invalid("Rust link edit requires one model-owned binding comment.");
            var comment = comments.Single();
            AnnotationPayload payload = System.Text.Json.JsonSerializer.Deserialize<AnnotationPayload>(
                comment.Content.Trim()[5..], Markup.AnnotationJson) ?? throw Invalid("Empty binding comment.");
            int index = payload.Bind.FindIndex(b => b.Id == id);
            payload.Bind[index] = payload.Bind[index] with { Source = new(symbol.Id) };
            string changed = text.Remove(comment.Start, comment.End - comment.Start)
                .Insert(comment.Start, Links.Comment(target.Language, payload));
            LinkEdit edit = Links.ApplyEdit(model, changed, pins);
            ProjectWorkflow.Render(new RustLinkEditResult(Schema.Version, "rust-link-edit", "updated",
                id, symbol, edit, Boundary), options);
            return 0;
        }
        List<RustResolvedLink> links = Resolve(source, declarations, target);
        RustLinksResult result = new(Schema.Version, "rust-links-result", "ready", target.Language, links, pins,
            StageEvidence.Seal(output, pins), [], Boundary);
        Files.WriteNew(Path.Combine(output, "result.json"), result);
        ProjectWorkflow.Render(result, options);
        return 0;
    }

    private static InputException Invalid(string message) => new(ErrorCode.InvalidModelBinding, message);
}
