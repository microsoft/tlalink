using System.Diagnostics;
using TlaLink;

namespace TlaLink.Tests;

public static class TestCli
{
    public static (int Code, string Json) Tla(string[] args, List<HiddenModelAction>? hidden = null)
    {
        string Value(string key) => args[Array.IndexOf(args, key) + 1];
        string model = FilePaths.Full(Value("--model"));
        string alias;
        List<string> bindingIds;
        if (args.Contains("--source", StringComparer.Ordinal))
        {
            List<string> sources = args.Select((arg, index) => (arg, index)).Where(e => e.arg == "--source")
                .Select(e => FilePaths.Full(args[e.index + 1])).ToList();
            List<string> Many(string key) => args.Select((arg, index) => (arg, index)).Where(e => e.arg == key)
                .Select(e => args[e.index + 1]).ToList();
            CSharpScope source = CSharpScope.Parse(sources, Many("--reference"),
                args.Contains("--define", StringComparer.Ordinal) ? Many("--define") : null);
            alias = source.Bindings.Select(b => b.Model).Distinct(StringComparer.Ordinal).Single();
            bindingIds = source.Bindings.Select(b => b.BindingId).Distinct(StringComparer.Ordinal).ToList();
            TlaDocument native = TlaBackend.Parse(model, Value("--jar"), 60);
            string text = Files.Read(model);
            foreach (string id in bindingIds)
            {
                if (text.Contains("\"" + id + "\"", StringComparison.Ordinal)) continue;
                string name = Markup.Name(id).Endpoint;
                var candidates = native.Endpoints.Where(e => e.Name == name).ToList();
                if (candidates.Any(e => e.Kind == "label")) candidates = candidates.Where(e => e.Kind == "label").ToList();
                if (candidates.Count != 1) throw new InvalidOperationException("Fixture needs an explicit formal endpoint: " + id);
                var endpoint = candidates[0];
                text = text.Insert(endpoint.Start, "(* @link " + Markup.Encode(new() { Bind = [new(id)] }) + " *) ");
                File.WriteAllText(model, text);
                native = TlaBackend.Parse(model, Value("--jar"), 60);
            }
        }
        else
        {
            InstrumentManifest manifest = Instrumentation.ReadManifest(Value("--manifest"));
            alias = manifest.Events.Select(e => e.Model).Distinct(StringComparer.Ordinal).Single();
            string originalScope = manifest.Fingerprints.Keys.Where(FilePaths.IsNativeAbsolute)
                .Single(p => Path.GetFileName(p).StartsWith("scope-", StringComparison.Ordinal) && Path.GetExtension(p) == ".json");
            return Run([.. args, "--scope", originalScope, "--target", alias]);
        }
        string scope = Path.Combine(Path.GetDirectoryName(model)!, "scope-" + Guid.NewGuid().ToString("N") + ".json");
        Files.WriteNew(scope, new CorrespondenceConfiguration(Schema.Version, "correspondence-scope", Markup.Version,
            [new(alias, "tla", [model], hidden, bindingIds)], []));
        return Run([.. args, "--scope", scope, "--target", alias]);
    }

    public static (int Code, string Json) Run(string[] args)
    {
        args = Normalize(args);
        TextWriter previous = Console.Out;
        using StringWriter writer = new(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            int code = TlaLink.Program.Main(args);
            return (code, writer.ToString());
        }
        finally { Console.SetOut(previous); }
    }

    private static string[] Normalize(string[] args)
    {
        if (args.Length == 0 || args[0] is "project" or "campaign" or "evidence" or "source" or "links" or
            "tla" or "veil" or "dafny" or "apalache" or "p" or "regression" or "integrated" or
            "synchronization" or "toolchain")
            return args;
        string[] prefix = args[0] switch {
            "doctor" => ["project", "check"], "run" => ["project", "run"],
            "accept" => ["project", "accept"], "record-review" => ["project", "review"],
            "expand" => ["project", "expand"], "project-schema" => ["project", "schema"],
            "check-stage" => ["project", "check-stage"],
            "report" when args.Contains("--project", StringComparer.Ordinal) => ["project", "report"],
            "report" => ["evidence", "report"], "gc" => ["evidence", "gc"],
            "inspect-source" => ["source", "inspect"], "prepare-sources" => ["source", "prepare"],
            "check-prepared-sources" => ["source", "check-prepared"],
            "symbols" => ["source", "symbols"],
            "inspect" => ["tla", "inspect"], "check" => ["tla", "check"], "review" => ["tla", "review"],
            "inputs" => ["tla", "inputs"], "instrument" => ["tla", "instrument"],
            "execute" => ["tla", "execute"], "validate-trace" => ["tla", "validate-trace"],
            "check-veil" => ["veil", "check"], "read-veil" => ["veil", "read"],
            "instrument-veil" => ["veil", "instrument"], "validate-veil-trace" => ["veil", "validate-trace"],
            "read-veil-trace" => ["veil", "read-trace"],
            "check-dafny" => ["dafny", "check"], "read-dafny" => ["dafny", "read"],
            "check-apalache" => ["apalache", "check"], "read-apalache" => ["apalache", "read"],
            "inspect-p" => ["p", "inspect"], "check-p" => ["p", "check"], "read-p" => ["p", "read"],
            "check-regression" => ["regression", "check"], "read-regression" => ["regression", "read"],
            "inspect-integrated" => ["integrated", "inspect"], "verify-integrated" => ["integrated", "verify"],
            "test-integrated" => ["integrated", "test"], "read-integrated" => ["integrated", "read"],
            "check-synchronization" => ["synchronization", "check"],
            _ => []
        };
        return prefix.Length == 0 ? args : [.. prefix, .. args[1..]];
    }

    public static void Restore(string project, string output, string config)
    {
        ProcessStartInfo start = new("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = output };
        foreach (string arg in new[] { "restore", project, "--configfile", config, "--nologo" }) start.ArgumentList.Add(arg);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not restore fixture.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(entireProcessTree: true); process.WaitForExit(); throw new InvalidOperationException("Fixture restore timed out."); }
        string log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(output, "restore.log"), log);
        if (process.ExitCode != 0) throw new InvalidOperationException(log);
    }
}
