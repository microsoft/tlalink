namespace TlaLink.Tests;

public static class TestTools
{
    public static IEnumerable<string> ImmutableAssets(string root, string? selection)
    {
        yield return typeof(TlaLink.Program).Assembly.Location;
        yield return typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location;
        yield return typeof(Microsoft.CodeAnalysis.CSharp.CSharpCompilation).Assembly.Location;
        string[] tools = selection switch
        {
            "--core" or "--diagnostics" or "--symbols" or "--veil" or "--veil-kinds" or "--veil-trace" or "--veil-scale" => [],
            "--leancil" => [Native("TLALINK_DOTNET11"), Native("TLALINK_LEANCIL"), Native("TLALINK_LEAN"), Native("TLALINK_LAKE")],
            "--apalache" => [Jar(root), Apalache(root)],
            "--p" => [PCompiler(root)],
            "--trace" or "--rust" or "--rust-next" or "--primitives" or "--links" or "--frontend" => [Jar(root)],
            "--integrated" or "--workflow" or "--evidence" => [Jar(root), Dafny(root)],
            null => [Jar(root), Apalache(root), Dafny(root), PCompiler(root)],
            _ => throw new ArgumentException("Unknown test selection: " + selection)
        };
        EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string tool in tools)
        {
            yield return tool;
            if (selection != "--leancil" && !Path.GetExtension(tool).Equals(".jar", StringComparison.OrdinalIgnoreCase))
                foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(tool)!, "*", options))
                    yield return file;
        }
        if (selection is not ("--core" or "--diagnostics" or "--symbols" or "--p" or "--veil" or "--veil-kinds" or "--veil-trace" or "--veil-scale" or "--leancil"))
            foreach (string file in JavaToolchain.Resolve().Fingerprints.Keys) yield return file;
        if (selection is null or "--p")
            foreach (string file in PTranslationTests.ImmutableAssets()) yield return file;
    }

    public static string Apalache(string root) => Resolve(root, "TLALINK_APALACHE_JAR", "apalache");

    public static string Jar(string root) => Resolve(root, "TLALINK_TLA_JAR", "tlc");

    public static string Dafny(string root) => Resolve(root, "TLALINK_DAFNY", "dafny");

    public static string PCompiler(string root) => Resolve(root, "TLALINK_P_COMPILER", "p");

    private static string Resolve(string root, string variable, string id)
    {
        AnalysisToolPin tool = ToolchainRestore.Catalogue().Single(tool => tool.Id == id);
        string installed = Path.Combine(root, ".tools", tool.Directory, tool.Entrypoint);
        string path = TlaLink.FilePaths.Full(Environment.GetEnvironmentVariable(variable) ?? installed);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Test prerequisite missing: {path}. Set {variable} to the selected local tool.", path);
        return path;
    }

    private static string Native(string variable)
    {
        string path = Environment.GetEnvironmentVariable(variable)
            ?? throw new FileNotFoundException("Set " + variable + " to the selected native tool.");
        path = FilePaths.Full(path);
        return File.Exists(path) ? path : throw new FileNotFoundException("Native test prerequisite missing: " + path);
    }
}
