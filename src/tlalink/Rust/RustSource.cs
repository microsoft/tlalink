using System.Text.Json;

namespace TlaLink;

public sealed record RustSourceAnalysis(int SchemaVersion, string Kind, string CargoManifest, List<string> Sources,
    ToolPin Bridge, ToolPin Cargo, ToolPin Rustc, List<string> Features, bool NoDefaultFeatures, string? Target = null,
    List<string>? ContextInputs = null);
public sealed record RustSourceRequest(int SchemaVersion, string Kind, string Manifest, List<string> Sources,
    List<string> Features, bool NoDefaultFeatures, string? Target);
public sealed record RustSourceLocation(string Path, int Line, int Column, int EndLine, int EndColumn);
public sealed record RustSourceSymbol(string Id, string Name, string Kind, string? Signature,
    RustSourceLocation Location, string? Parent);
public sealed record RustSourceReference(string Target, string? Member, string Expression, RustSourceLocation Location);
public sealed record RustSourceCall(string Caller, string? Target, string Dispatch, string Expression,
    RustSourceLocation Location, bool InNestedFunction);
public sealed record RustSourceMember(string Symbol, List<RustSourceCall> Calls, List<RustSourceLocation> Awaits);
public sealed record RustSourceNative(int SchemaVersion, string Kind, string Status, string AnalyzerVersion,
    List<RustSourceSymbol> Symbols, List<RustSourceMember> Members, List<RustSourceReference> References,
    Dictionary<string, string> Inputs, List<string> Diagnostics, List<string> Limitations, List<RustSourceLocation> Inactive);
public sealed record RustSourceCompilerContext(string Version, List<string> Features, bool NoDefaultFeatures, string? Target);
public sealed record RustSourceResult(int SchemaVersion, string Kind, string Status, string Claim,
    string Config, string ConfigSha256, string Directory, int TimeoutSeconds, RustSourceNative Native,
    SourceSymbolQuery? Query, List<RustSourceSymbol> Symbols, List<RustSourceCall> Calls,
    List<RustSourceReference> References, Dictionary<string, string> Fingerprints,
    Dictionary<string, string> Artifacts, List<Issue> Diagnostics, string Boundary, RustSourceCompilerContext Compiler)
    : IAnalysisResult, IArtifactEvidence;

public static class RustSource
{
    public const string Boundary = "Pinned rust-analyzer library facts in an explicit Cargo context. Native monikers, " +
        "types, selected-source references and explicit calls are structural evidence, not compiler-build proof, " +
        "runtime dispatch, source/model correspondence, automatic instrumentation or Rust refinement.";

    internal static RustSourceAnalysis Load(string path, Dictionary<string, string> pins)
    {
        path = FilePaths.Full(path);
        RustSourceAnalysis config = JsonSerializer.Deserialize<RustSourceAnalysis>(Files.ReadPinned(path, pins), ProjectInputs.Json)
            ?? throw Invalid("Empty Rust source analysis.");
        if (config.SchemaVersion != Schema.Version || config.Kind != "rust-source-analysis" ||
            config.Sources.Count is < 1 or > 1000 || config.Features.Any(string.IsNullOrWhiteSpace) ||
            config.Features.Distinct(StringComparer.Ordinal).Count() != config.Features.Count)
            throw Invalid("Expected schema-4 rust-source-analysis with explicit sources and unique features.");
        string root = Path.GetDirectoryName(path)!;
        string Resolve(string p) => FilePaths.Full(p, root);
        config = config with {
            CargoManifest = Resolve(config.CargoManifest), Sources = config.Sources.Select(Resolve).ToList(),
            ContextInputs = config.ContextInputs?.Select(Resolve).ToList(),
            Bridge = config.Bridge with { Path = Resolve(config.Bridge.Path) },
            Cargo = config.Cargo with { Path = Resolve(config.Cargo.Path) },
            Rustc = config.Rustc with { Path = Resolve(config.Rustc.Path) }
        };
        if (Path.GetFileName(config.CargoManifest) != "Cargo.toml" ||
            config.Sources.Distinct(FilePaths.Comparer).Count() != config.Sources.Count)
            throw Invalid("Rust source analysis needs Cargo.toml and distinct source paths.");
        foreach (string source in config.Sources)
        {
            if (Path.GetExtension(source) != ".rs") throw Invalid("Rust sources must be explicit .rs paths.");
            _ = ProjectAcceptance.SafePath(Path.GetDirectoryName(config.CargoManifest)!,
                Path.GetRelativePath(Path.GetDirectoryName(config.CargoManifest)!, source));
        }
        foreach (string file in RustWorkspace.Inputs(config.CargoManifest, config.Sources, config.ContextInputs))
            Files.Pin(pins, file, Files.Hash(file));
        foreach (ToolPin tool in new[] { config.Bridge, config.Cargo, config.Rustc }) RustExecution.PinTool(tool, pins);
        return config;
    }

    public static int Run(CliOptions options)
    {
        if (options.Command == "read-rust-source")
            return StageEvidence.Read<RustSourceResult>(options, "rust-source-result", Validate);
        SourceSymbolQuery? query = options.Command == "rust-symbols" ? Query(options) : null;
        RustSourceResult result = Check(FilePaths.Full(options.Required("config")), FilePaths.Full(options.Required("output")),
            options.Timeout, query);
        ProjectWorkflow.Render(result, options);
        return result.Status == "incomplete" ? 2 : result.Status is "not-found" or "ambiguous" ? 1 : 0;
    }

    public static RustSourceResult Check(string configPath, string output, int timeout, SourceSymbolQuery? query = null)
    {
        configPath = FilePaths.Full(configPath); output = FilePaths.Full(output);
        if (System.IO.Directory.Exists(output) || File.Exists(output)) throw Invalid("Rust source output must be new.");
        Dictionary<string, string> pins = new(FilePaths.Comparer);
        RustSourceAnalysis config = Load(configPath, pins);
        Program.PinTool(pins);
        System.IO.Directory.CreateDirectory(output);
        RustSourceCompilerContext compiler = new(RustExecution.CompilerVersion(config.Rustc.Path, output, timeout),
            config.Features, config.NoDefaultFeatures, config.Target);
        string workspace = Path.Combine(output, "workspace"), root = Path.GetDirectoryName(config.CargoManifest)!;
        RustWorkspace.Copy(config.CargoManifest, RustWorkspace.Inputs(config.CargoManifest, config.Sources, config.ContextInputs),
            workspace, pins);
        RustSourceRequest request = new(Schema.Version, "rust-source-request", Path.Combine(workspace, "Cargo.toml"),
            config.Sources.Select(p => FilePaths.Full(Path.GetRelativePath(root, p), workspace)).ToList(),
            config.Features, config.NoDefaultFeatures, config.Target);
        string requestPath = Path.Combine(output, "rust-source.request.json");
        Files.WriteNew(requestPath, request);
        string home = System.IO.Directory.CreateDirectory(Path.Combine(output, "cargo-home")).FullName;
        Dictionary<string, string> environment = new(StringComparer.Ordinal) {
            ["RUSTC"] = config.Rustc.Path, ["CARGO"] = config.Cargo.Path, ["CARGO_HOME"] = home,
            ["PATH"] = Path.GetDirectoryName(config.Cargo.Path) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH")
        };
        string text = RustExecution.Invoke(config.Bridge.Path, [requestPath], Path.GetPathRoot(output)!, timeout,
            "rust-source", environment, output, allowIncomplete: true);
        RustSourceNative raw = JsonSerializer.Deserialize<RustSourceNative>(text, ProjectInputs.Json)
            ?? throw Invalid("Empty Rust source bridge result.");
        Files.WriteNew(Path.Combine(output, "native.json"), raw);
        RustSourceNative native = Map(raw, config, request);
        foreach (var input in native.Inputs) Files.Pin(pins, input.Key, input.Value);
        IntegratedInputs.CheckPins(pins);
        var projection = Project(native, query, config);
        RustSourceResult result = new(Schema.Version, "rust-source-result", projection.Status, "rust-source-structure",
            configPath, Files.Hash(configPath), output, timeout, native, query, projection.Symbols,
            projection.Calls, projection.References, pins, StageEvidence.Seal(output, pins), projection.Issues, Boundary, compiler);
        Files.WriteNew(Path.Combine(output, "result.json"), result);
        return result;
    }

    private static RustSourceNative Map(RustSourceNative raw, RustSourceAnalysis config, RustSourceRequest request)
    {
        if (config.SchemaVersion != Schema.Version || config.Kind != "rust-source-analysis" ||
            request.SchemaVersion != Schema.Version || request.Kind != "rust-source-request" ||
            request.Sources.Count != config.Sources.Count ||
            request.Sources.Distinct(FilePaths.Comparer).Count() != request.Sources.Count ||
            !request.Features.SequenceEqual(config.Features) || request.NoDefaultFeatures != config.NoDefaultFeatures ||
            request.Target != config.Target ||
            raw.SchemaVersion != Schema.Version || raw.Kind != "rust-source-native" ||
            raw.Status is not ("ready" or "incomplete") || raw.Inputs.Count == 0)
            throw Invalid("Unsupported Rust source bridge result.");
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream("TlaLink.native-toolchain.json")!;
        string expected = Setup.NativeToolchainDocument.Read(new StreamReader(stream).ReadToEnd()).rust.analyzer_version;
        if (raw.AnalyzerVersion != expected) throw Invalid("Rust analyzer library version differs from the shared pin.");
        Dictionary<string, string> sources = request.Sources.Select((p, i) => (p, config.Sources[i]))
            .ToDictionary(p => p.p, p => p.Item2, FilePaths.Comparer);
        string PathOf(string p) => sources.GetValueOrDefault(p) ?? p;
        RustSourceLocation At(RustSourceLocation place)
        {
            if (!sources.ContainsKey(place.Path) || place.Line < 1 || place.Column < 1 ||
                place.EndLine < place.Line || place.EndColumn < 1)
                throw Invalid("Rust source location is outside the explicit selected sources.");
            return place with { Path = PathOf(place.Path) };
        }
        List<RustSourceSymbol> symbols = raw.Symbols.Select(s => s with { Location = At(s.Location) }).ToList();
        if (symbols.Any(s => string.IsNullOrWhiteSpace(s.Id)) ||
            symbols.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != symbols.Count)
            throw Invalid("Rust source declaration identities are missing or duplicated.");
        RustSourceCall Call(RustSourceCall c) => c with { Location = At(c.Location) };
        List<RustSourceMember> members = raw.Members.Select(m => m with {
            Calls = m.Calls.Select(Call).ToList(), Awaits = m.Awaits.Select(At).ToList()
        }).ToList();
        if (members.Any(m => !symbols.Any(s => s.Id == m.Symbol)) ||
            config.Sources.Any(p => !raw.Inputs.ContainsKey(sources.Single(s => s.Value == p).Key)))
            throw Invalid("Rust member facts or input closure disagree with selected declarations/sources.");
        Dictionary<string, string> inputs = new(FilePaths.Comparer);
        foreach (var input in raw.Inputs) Files.Pin(inputs, PathOf(input.Key), input.Value);
        return raw with { Symbols = symbols, Members = members,
            References = raw.References.Select(r => r with { Location = At(r.Location) }).ToList(), Inputs = inputs,
            Inactive = raw.Inactive.Select(At).ToList() };
    }

    private static (string Status, List<RustSourceSymbol> Symbols, List<RustSourceCall> Calls,
        List<RustSourceReference> References, List<Issue> Issues) Project(RustSourceNative native,
        SourceSymbolQuery? query, RustSourceAnalysis config)
    {
        List<Issue> issues = native.Diagnostics.Select(d => new Issue(ErrorCode.UnresolvedCompilation, d)).ToList();
        List<RustSourceSymbol> selected = native.Symbols;
        List<RustSourceCall> calls = native.Members.SelectMany(m => m.Calls).ToList();
        List<RustSourceReference> references = native.References;
        if (query != null)
        {
            if (query.Action == "find")
                selected = selected.Where(s => s.Name == query.Name || s.Id == query.Name || s.Signature == query.Name).ToList();
            else if (query.Action == "resolve")
            {
                string file = query.File ?? (config.Sources.Count == 1 ? config.Sources[0] :
                    throw Invalid("Rust position lookup requires --file with multiple sources."));
                file = FilePaths.Full(file);
                if (!config.Sources.Contains(file, FilePaths.Comparer)) throw Invalid("Rust --file must be selected.");
                selected = selected.Where(s => FilePaths.Comparer.Equals(s.Location.Path, file) &&
                    query.Line >= s.Location.Line && query.Line <= s.Location.EndLine &&
                    (query.Column == null || (query.Line > s.Location.Line || query.Column >= s.Location.Column) &&
                        (query.Line < s.Location.EndLine || query.Column < s.Location.EndColumn))).ToList();
                selected = selected.Where(s => !selected.Any(child => child.Parent == s.Id)).ToList();
            }
            else selected = selected.Where(s => s.Id == query.Id).ToList();
            if (selected.Count == 1)
            {
                string id = selected.Single().Id;
                calls = query.Action == "callers" ? calls.Where(c => c.Target == id).ToList() :
                    calls.Where(c => c.Caller == id).ToList();
                references = references.Where(r => r.Target == id).ToList();
            }
            else { calls = []; references = []; }
        }
        string status = native.Status == "incomplete" ? "incomplete" : query == null ? "ready" :
            selected.Count == 0 ? "not-found" : query.Action != "find" && selected.Count != 1 ? "ambiguous" :
            query.Action == "find" ? "found" : "resolved";
        if (status == "not-found") issues.Add(new(ErrorCode.SourceSymbolNotFound, "No native Rust declaration matched."));
        if (status == "ambiguous") issues.Add(new(ErrorCode.SourceSymbolAmbiguous, "Rust query is ambiguous; no declaration was chosen."));
        return (status, selected, calls, references, issues);
    }

    public static List<Issue> Validate(RustSourceResult result, string directory, bool current)
    {
        try
        {
            if (result.SchemaVersion != Schema.Version || result.Kind != "rust-source-result" ||
                result.Claim != "rust-source-structure" || result.Boundary != Boundary ||
                !result.Fingerprints.TryGetValue(result.Config, out string? hash) || hash != result.ConfigSha256)
                throw Invalid("Rust source result identity is inconsistent.");
            RustSourceAnalysis config = ProjectInputs.Read<RustSourceAnalysis>(StageEvidence.Archived(directory, hash));
            string root = Path.GetDirectoryName(result.Config)!;
            config = config with {
                Sources = config.Sources.Select(p => FilePaths.Full(p, root)).ToList(),
                CargoManifest = FilePaths.Full(config.CargoManifest, root),
                ContextInputs = config.ContextInputs?.Select(p => FilePaths.Full(p, root)).ToList(),
                Bridge = config.Bridge with { Path = FilePaths.Full(config.Bridge.Path, root) },
                Cargo = config.Cargo with { Path = FilePaths.Full(config.Cargo.Path, root) },
                Rustc = config.Rustc with { Path = FilePaths.Full(config.Rustc.Path, root) }
            };
            foreach (ToolPin tool in new[] { config.Bridge, config.Cargo, config.Rustc })
                if (result.Fingerprints.GetValueOrDefault(tool.Path) != tool.Sha256.ToLowerInvariant())
                    throw Invalid("Rust source evidence differs from its declared tool pin.");
            foreach (string input in RustWorkspace.Inputs(config.CargoManifest, config.Sources, config.ContextInputs, requirePresent: false))
                if (!result.Fingerprints.ContainsKey(input))
                    throw Invalid("Rust source evidence omits an explicit workspace input.");
            RustSourceRequest request = ProjectInputs.Read<RustSourceRequest>(Path.Combine(directory, "rust-source.request.json"));
            RustSourceNative raw = ProjectInputs.Read<RustSourceNative>(Path.Combine(directory, "native.json"));
            RustSourceNative native = Map(raw, config, request);
            var projection = Project(native, result.Query, config);
            if (Schema.Hash(native) != Schema.Hash(result.Native) || result.Status != projection.Status ||
                Schema.Hash(result.Symbols) != Schema.Hash(projection.Symbols) ||
                Schema.Hash(result.Calls) != Schema.Hash(projection.Calls) ||
                Schema.Hash(result.References) != Schema.Hash(projection.References) ||
                !result.Diagnostics.SequenceEqual(projection.Issues) ||
                Schema.Hash(result.Compiler.Features) != Schema.Hash(config.Features) ||
                result.Compiler.NoDefaultFeatures != config.NoDefaultFeatures || result.Compiler.Target != config.Target ||
                Files.Read(Path.Combine(directory, "rustc-version.log")).Trim() != result.Compiler.Version ||
                native.Inputs.Any(p => result.Fingerprints.GetValueOrDefault(p.Key) != p.Value))
                throw Invalid("Rust source result differs from archived native facts.");
            return [];
        }
        catch (Exception error) when (error is InputException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [new(ErrorCode.WorkflowStageInconsistent, "Rust source evidence: " + error.Message)];
        }
    }

    private static SourceSymbolQuery Query(CliOptions options)
    {
        string action = options.Action!;
        string[] selectors = action switch {
            "find" => ["name"], "resolve" => ["file", "line", "column"], _ => ["id"]
        };
        if (new[] { "name", "id", "file", "line", "column" }.Except(selectors).Any(options.Has))
            throw Invalid("Rust symbol selectors do not match the selected query.");
        int? Coordinate(string name)
        {
            if (!options.Has(name)) return null;
            if (!int.TryParse(options.Required(name), out int value) || value < 1)
                throw Invalid("Rust source coordinates are positive and one-based.");
            return value;
        }
        return new(action, action == "find" ? options.Required("name") : null,
            action is not ("find" or "resolve") ? options.Required("id") : null,
            options.Optional("file"), action == "resolve" ? Coordinate("line") ?? throw Invalid("Rust resolve requires --line.") : null,
            action == "resolve" ? Coordinate("column") : null);
    }

    private static InputException Invalid(string message) => new(ErrorCode.InvalidSymbolQuery, message);
}
