namespace TlaLink;

public sealed class CliOptions
{
    internal static readonly string[] AnnotationCommands = [
        "links", "inspect-source", "inspect", "check", "review", "instrument", "validate-trace",
        "inspect-integrated", "verify-integrated", "test-integrated", "check-veil",
        "instrument-veil", "validate-veil-trace"];
    private readonly Dictionary<string, List<string>> values = [];
    public string Command { get; }
    public string? Action { get; }
    public string DisplayCommand { get; }
    public CliOptions(string[] args)
    {
        if (args.Length == 0) throw new InputException("Usage: TlaLink <project|campaign|evidence|source|links|tla|veil|leancil|dafny|apalache|p|rust|regression|integrated|synchronization|toolchain> <action> [--option value ...]");
        int optionStart = 1;
        if (args[0] == "project")
        {
            Action = args.Length > 1 ? args[1] : throw new InputException(
                "Usage: project <check|run|accept|review|report|expand|schema|hash|check-stage> [--option value ...].");
            Command = Action switch {
                "check" => "doctor",
                "run" => "run",
                "accept" => "accept",
                "review" => "record-review",
                "report" => "report",
                "expand" => "expand",
                "schema" => "project-schema",
                "hash" => "project-hash",
                "check-stage" => "check-stage",
                _ => throw new InputException("Unknown project action: " + Action)
            };
            optionStart = 2;
        }
        else if (args[0] == "campaign")
        {
            Action = args.Length > 1 ? args[1] : throw new InputException(
                "Usage: campaign report --manifest <campaign.json> --output <report.md>.");
            Command = Action == "report" ? "campaign-report" :
                throw new InputException("Unknown campaign action: " + Action);
            optionStart = 2;
        }
        else if (args[0] == "evidence")
        {
            Action = RequireAction(args, "evidence <report|gc>");
            Command = Action switch { "report" => "report", "gc" => "gc",
                _ => throw new InputException("Unknown evidence action: " + Action) };
            optionStart = 2;
        }
        else if (args[0] == "source")
        {
            Action = RequireAction(args, "source <inspect|symbols|prepare|check-prepared>");
            Command = Action switch {
                "inspect" => "inspect-source", "symbols" => "symbols",
                "prepare" => "prepare-sources", "check-prepared" => "check-prepared-sources",
                _ => throw new InputException("Unknown source action: " + Action)
            };
            optionStart = 2;
            if (Action == "symbols")
            {
                Action = args.Length > 2 && args[2] is "find" or "show" or "resolve" or
                    "references" or "callers" or "callees" or "describe" ? args[2] :
                    throw new InputException(ErrorCode.InvalidSymbolQuery,
                        "Usage: source symbols <find|show|resolve|references|callers|callees|describe> --source <file>.");
                optionStart = 3;
            }
        }
        else if (args[0] == "tla")
        {
            Action = RequireAction(args, "tla <inspect|check|review|inputs|instrument|execute|validate-trace>");
            Command = Action switch {
                "inspect" => "inspect", "check" => "check", "review" => "review", "inputs" => "inputs",
                "instrument" => "instrument", "execute" => "execute", "validate-trace" => "validate-trace",
                _ => throw new InputException("Unknown tla action: " + Action)
            };
            optionStart = 2;
        }
        else if (args[0] == "veil")
        {
            Action = RequireAction(args, "veil <check|read|instrument|validate-trace|read-trace>");
            Command = Action switch {
                "check" => "check-veil", "read" => "read-veil", "instrument" => "instrument-veil",
                "validate-trace" => "validate-veil-trace", "read-trace" => "read-veil-trace",
                _ => throw new InputException("Unknown veil action: " + Action)
            };
            optionStart = 2;
        }
        else if (args[0] is "dafny" or "apalache" or "p" or "rust" or "regression" or "integrated" or "synchronization" or "leancil")
        {
            string group = args[0];
            Action = RequireAction(args, group + " <action>");
            Command = (group, Action) switch {
                ("dafny", "check") => "check-dafny", ("dafny", "read") => "read-dafny",
                ("leancil", "check") => "check-leancil", ("leancil", "read") => "read-leancil",
                ("apalache", "check") => "check-apalache", ("apalache", "read") => "read-apalache",
                ("p", "inspect") => "inspect-p", ("p", "check") => "check-p", ("p", "read") => "read-p",
                ("rust", "check") => "check-rust", ("rust", "read") => "read-rust",
                ("rust", "inspect") => "inspect-rust-source", ("rust", "read-source") => "read-rust-source",
                ("rust", "symbols") => "rust-symbols",
                ("rust", "links") => "rust-links",
                ("regression", "check") => "check-regression", ("regression", "read") => "read-regression",
                ("integrated", "inspect") => "inspect-integrated", ("integrated", "verify") => "verify-integrated",
                ("integrated", "test") => "test-integrated", ("integrated", "read") => "read-integrated",
                ("synchronization", "check") => "check-synchronization",
                _ => throw new InputException("Unknown " + group + " action: " + Action)
            };
            optionStart = 2;
            if (group == "rust" && Action == "symbols")
            {
                Action = args.Length > 2 && args[2] is "find" or "show" or "resolve" or
                    "references" or "callers" or "callees" or "describe" ? args[2] :
                    throw new InputException(ErrorCode.InvalidSymbolQuery,
                        "Usage: rust symbols <find|show|resolve|references|callers|callees|describe> --config <file> --output <new-directory>.");
                optionStart = 3;
            }
        }
        else Command = args[0];
        if (args[0] is not ("project" or "campaign" or "evidence" or "source" or "links" or "tla" or "veil" or
            "dafny" or "apalache" or "p" or "rust" or "regression" or "integrated" or "synchronization" or "leancil" or "toolchain"))
            throw new InputException("Commands use a task namespace; run TlaLink without arguments for the namespace list.");
        if (Command == "toolchain")
            Action = args.Length > 1 && args[1] == "restore" ? args[1] :
                throw new InputException("Usage: toolchain restore [--directory <cache>] [--tool <id> ...] [--offline true|false] [--exclusive true|false].");
        if (Command == "symbols" && args[0] != "source")
            Action = args.Length > 1 && args[1] is "find" or "show" or "resolve" or
                "references" or "callers" or "callees" or "describe" ? args[1] :
                throw new InputException(ErrorCode.InvalidSymbolQuery, "Usage: symbols <find|show|resolve|references|callers|callees|describe> --source <file> [--option value ...].");
        if (Command == "links")
            Action = args.Length > 1 && args[1] is "list" or "check" or "inspect" or "set" or "remove" or "migrate" ? args[1] :
                throw new InputException(ErrorCode.InvalidAnnotation, "Usage: links <list|check|inspect|set|remove|migrate> --scope <file> [--target <alias>].");
        Dictionary<string, string[]> allowed = new()
        {
            ["toolchain"] = ["directory", "tool", "offline", "exclusive", "timeout", "format"],
            ["prepare-sources"] = ["manifest", "output", "timeout", "format"],
            ["check-prepared-sources"] = ["result", "format"],
            ["report"] = ["manifest", "project", "run", "source-report", "source-inventory", "output", "format"],
            ["campaign-report"] = ["manifest", "output", "format"],
            ["inspect-source"] = ["source", "reference", "define", "output", "format", "nullable", "framework-references", "regression-result"],
            ["symbols"] = ["source", "reference", "define", "output", "format", "nullable", "framework-references", "regression-result", "name", "id", "file", "line", "column"],
            ["links"] = ["scope", "target", "source", "reference", "define", "nullable", "framework-references",
                "regression-result", "jar", "dafny", "p", "binding", "endpoint", "symbol", "syntax", "tokens",
                "match", "expected-matches", "capture", "clear-capture", "reason", "output", "timeout", "format", "apply", "strip-source", "reason-policy",
                "context", "view", "include-unlinked", "calls", "source-file", "kind", "status", "capture-point",
                "search", "section", "offset", "limit", "group-by", "callee-source", "callee-limit", "callee-max-lines"],
            ["check-synchronization"] = ["scope", "reference", "define", "language-version", "jar", "timeout", "format"],
            ["check-dafny"] = ["config", "dafny", "output", "timeout", "format"],
            ["check-leancil"] = ["config", "output", "timeout", "format", "reference", "define", "language-version", "framework-references"],
            ["read-leancil"] = ["result", "current", "format"],
            ["read-dafny"] = ["result", "current", "format"],
            ["check-veil"] = ["config", "reference", "define", "language-version", "framework-references", "output", "timeout", "format"],
            ["read-veil"] = ["result", "current", "format"],
            ["instrument-veil"] = ["config", "reference", "define", "language-version", "framework-references",
                "assembly-name", "public-key", "output", "timeout", "format"],
            ["validate-veil-trace"] = ["config", "manifest", "trace", "execution", "reference", "define",
                "language-version", "framework-references", "assembly-name", "public-key", "output", "timeout", "format"],
            ["read-veil-trace"] = ["result", "current", "format"],
            ["check-regression"] = ["config", "output", "timeout", "format"],
            ["read-regression"] = ["result", "current", "format"],
            ["check-apalache"] = ["config", "apalache", "jar", "output", "timeout", "format"],
            ["read-apalache"] = ["result", "current", "format"],
            ["inspect-p"] = ["config", "p", "output", "reference", "define", "timeout", "format"],
            ["check-p"] = ["config", "p", "output", "reference", "define", "timeout", "format"],
            ["read-p"] = ["result", "current", "format"],
            ["check-rust"] = ["config", "jar", "output", "timeout", "format", "arg"],
            ["read-rust"] = ["result", "current", "format"],
            ["inspect-rust-source"] = ["config", "output", "timeout", "format"],
            ["read-rust-source"] = ["result", "current", "format"],
            ["rust-symbols"] = ["config", "output", "timeout", "format", "name", "id", "file", "line", "column"],
            ["rust-links"] = ["config", "output", "timeout", "format", "jar", "binding", "symbol"],
            ["gc"] = ["store", "pins", "grace-hours", "apply", "exclusive", "output", "format"],
            ["expand"] = ["project", "output", "format"],
            ["project-schema"] = ["output", "format"],
            ["project-hash"] = ["file", "normalized-line-hashing", "format"],
            ["doctor"] = ["project", "scenario", "format"],
            ["run"] = ["project", "scenario", "output", "format", "fresh"],
            ["check-stage"] = ["project", "scenario", "stage", "fingerprint", "workers", "max-heap-mib", "timeout", "format"],
            ["accept"] = ["project", "run", "output", "format"],
            ["record-review"] = ["project", "obligation", "reviewer", "rationale", "disposition", "evidence", "origin", "selection", "format"],
            ["inspect"] = ["source", "model", "reference", "define", "jar", "timeout", "format"],
            ["check"] = ["source", "model", "reference", "define", "jar", "timeout", "format", "baseline", "snapshot"],
            ["review"] = ["source", "model", "reference", "define", "jar", "timeout", "format", "step", "baseline", "snapshot"],
            ["inputs"] = ["model", "jar", "timeout", "format"],
            ["instrument"] = ["source", "model", "reference", "define", "jar", "timeout", "format", "output", "module-path", "assembly-name", "public-key"],
            ["execute"] = ["manifest", "project", "trace", "output", "timeout", "format", "arg"],
            ["validate-trace"] = ["model", "manifest", "trace", "config", "execution", "jar", "output", "timeout", "format", "init", "next", "workers", "max-heap-mib", "module-path"],
            ["inspect-integrated"] = ["bindings", "dafny", "jar", "reference", "define", "output", "baseline", "timeout", "format"],
            ["verify-integrated"] = ["bindings", "dafny", "jar", "reference", "define", "output", "baseline", "timeout", "format"],
            ["test-integrated"] = ["bindings", "dafny", "jar", "reference", "define", "output", "baseline", "timeout", "format"],
            ["read-integrated"] = ["result", "current", "format", "timeout"]
        };
        if (!allowed.TryGetValue(Command, out string[]? options)) throw new InputException("Unknown command: " + Command);
        if (AnnotationCommands.Contains(Command, StringComparer.Ordinal))
            options = [.. options, "annotation-version"];
        if (Command is "inspect" or "check" or "review" or "instrument" or "validate-trace")
            options = [.. options, "scope", "target"];
        if (Command == "inspect-source") options = [.. options, "scope"];
        if (Command is "links" or "symbols" or "inspect-source" or "inspect" or "check" or "review" or "instrument" or
            "inspect-integrated" or "verify-integrated" or "test-integrated" or "inspect-p" or "check-p")
            options = [.. options, "language-version"];
        if (Command is "check-synchronization" or "inspect-integrated" or "verify-integrated" or "test-integrated" or "inspect-p" or "check-p")
            options = [.. options, "framework-references"];
        HashSet<string> repeated = ["source", "model", "reference", "define", "arg", "evidence", "capture", "module-path"];
        if (Command == "toolchain") repeated.Add("tool");
        if (Command == "report") repeated.Add("run");
        if (Command == "links" && Action == "inspect")
            repeated.UnionWith(["binding", "endpoint", "symbol", "syntax", "source-file", "kind", "status", "capture-point", "section"]);
        if (Command is "links" or "toolchain") optionStart = 2;
        for (int i = optionStart; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length) throw new InputException("Options require --name value.");
            string name = args[i][2..];
            if (!options.Contains(name)) throw new InputException("Unknown option: " + args[i]);
            if (values.ContainsKey(name) && !repeated.Contains(name)) throw new InputException("Repeated option: " + args[i]);
            if (!values.TryGetValue(name, out List<string>? list)) values[name] = list = [];
            list.Add(args[i + 1]);
        }
        if (args[0] == "report" && Has("project"))
            throw new InputException("Project reports use `project report`; top-level `report` renders an authored evidence manifest.");
        DisplayCommand = args[0] + " " + Action;
        if (Get("format", "json") is not ("json" or "text" or "summary") &&
            !(Command == "links" && Action == "inspect" && Get("format", "json") == "markdown"))
            throw new InputException("Format must be json, text or summary; links inspect also accepts markdown.");
        if (Command == "links" && Action != "inspect" && new[] { "context", "view", "include-unlinked", "calls",
            "source-file", "kind", "status", "capture-point", "search", "section", "offset", "limit",
            "group-by", "callee-source", "callee-limit", "callee-max-lines" }.Any(Has))
            throw new InputException(ErrorCode.InvalidAnnotation, "Inspection filters and presentation options require links inspect.");
        int maximum = Command == "check-stage" ? ProjectWorkflow.MaxStageTimeoutSeconds : 7200;
        if (!int.TryParse(Get("timeout", "30"), out int timeout) || timeout < 1 || timeout > maximum) throw new InputException($"Timeout must be 1..{maximum} seconds.");
    }

    public string Get(string name, string fallback) => values.TryGetValue(name, out List<string>? list) ? list.Single() : fallback;
    public string Required(string name) => values.TryGetValue(name, out List<string>? list) ? list.Single() : throw new InputException("Required option: --" + name);
    public string? Optional(string name) => values.TryGetValue(name, out List<string>? list) ? list.Single() : null;
    public List<string> Many(string name) => values.GetValueOrDefault(name, []);
    public bool Has(string name) => values.ContainsKey(name);
    public int Timeout => int.Parse(Get("timeout", "30"), System.Globalization.CultureInfo.InvariantCulture);
    public int AnnotationVersion => int.TryParse(Optional("annotation-version"), out int version) ? version : 0;

    private static string RequireAction(string[] args, string usage) =>
        args.Length > 1 ? args[1] : throw new InputException("Usage: " + usage + " [--option value ...].");
}
