using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;

namespace TlaLink;

public sealed record CSharpCompilerContext(string LanguageVersion, string Nullable, bool IncludeFrameworkReferences);

public static class CSharpLanguages
{
    public const string Default = "14";

    public static bool Supported(string? version) => version is "8" or "14";

    public static LanguageVersion Parse(string version) => version switch {
        "8" => LanguageVersion.CSharp8,
        "14" => LanguageVersion.CSharp14,
        _ => throw new InputException(ErrorCode.UnresolvedCompilation, "C# language version must be 8 or 14.")
    };

    public static bool Observed(string? version, out string canonical)
    {
        canonical = version switch { "8" or "8.0" => "8", "14" or "14.0" => "14", _ => "" };
        return canonical.Length != 0;
    }

    public static bool Matches(string? observed, string requested) =>
        Observed(observed, out string canonical) && canonical == requested;

    /// <summary>
    /// Parses a framework-reference mode: <c>implicit</c> adds the running runtime's framework assemblies,
    /// <c>explicit</c> compiles against the supplied references only. Other values yield null.
    /// </summary>
    public static bool? IncludeFrameworkReferences(string? mode) => mode switch { "implicit" => true, "explicit" => false, _ => null };

    /// <summary>Reads <c>--framework-references</c>; explicit mode requires at least one <c>--reference</c>.</summary>
    internal static bool IncludeFrameworkReferences(CliOptions options)
    {
        bool include = IncludeFrameworkReferences(options.Get("framework-references", "implicit"))
            ?? throw new InputException(ErrorCode.UnresolvedCompilation, "--framework-references must be implicit or explicit.");
        if (!include && options.Many("reference").Count == 0)
            throw new InputException(ErrorCode.UnresolvedCompilation, "Explicit framework references require --reference paths.");
        return include;
    }

    public static string Archived(Dictionary<string, string> pins)
    {
        if (!pins.TryGetValue("tool:csharp-context", out string? text))
            throw new InputException(ErrorCode.UnresolvedCompilation, "Missing archived C# compiler context.");
        CSharpCompilerContext context = JsonSerializer.Deserialize<CSharpCompilerContext>(text, ProjectInputs.Json)
            ?? throw new InputException(ErrorCode.UnresolvedCompilation, "Empty archived C# compiler context.");
        if (!Supported(context.LanguageVersion))
            throw new InputException(ErrorCode.UnresolvedCompilation, "Invalid archived C# language version.");
        return context.LanguageVersion;
    }
}
