namespace TlaLink;

internal sealed record VeilPrimitiveInstance(InstanceAnnotation Instance, NativeDeclarationSpan State);
internal sealed record VeilNativeState(string Name, string Type, int IndexArity, string ResultType);
internal sealed record VeilNativeAction(string Name, List<string> References);
internal sealed record VeilPrimitiveNative(string Module, List<VeilNativeState> States,
    List<VeilNativeAction> Actions, List<string> Imports);

internal static class VeilPrimitiveInstances
{
    internal static bool TypeMatches(PrimitiveManifest primitive, string module, VeilNativeState state,
        int indexArity) => state.IndexArity == indexArity &&
        (primitive.PrimitiveKind switch
        {
            "register" => state.ResultType.StartsWith("Option ", StringComparison.Ordinal),
            "latch" or "once" => state.ResultType == "String",
            _ => state.ResultType == module + ".State" ||
                state.ResultType.StartsWith(module + ".State ", StringComparison.Ordinal)
        });

    internal static List<string> MissingReferences(PrimitiveOperation operation, PrimitiveManifest primitive,
        string module, VeilNativeAction action)
    {
        string Qualified(string name) => module + "." + (primitive.PrimitiveKind == "custom"
            ? name : char.ToLowerInvariant(name[0]) + name[1..]);
        return (operation.Actions ?? []).Where(a => !a.EndsWith("?", StringComparison.Ordinal))
            .Concat(new[] { operation.Role == "wait" ? operation.Wait : null }.OfType<string>())
            .Concat(new[] { operation.Precondition }.OfType<string>())
            .Select(Qualified).Distinct(StringComparer.Ordinal)
            .Where(name => !action.References.Contains(name, StringComparer.Ordinal))
            .ToList();
    }

    internal static List<VeilPrimitiveInstance> Parse(string path, string text,
        IEnumerable<NativeDeclarationSpan> declarations)
    {
        List<(int Start, int End, string Content)> comments = Links.Comments(text, "veil");
        List<NativeDeclarationSpan> states = declarations.Where(d => d.Endpoint.Kind == "state" &&
            FilePaths.Comparer.Equals(d.Endpoint.Location.Path, path)).OrderBy(d => d.Start).ToList();
        List<VeilPrimitiveInstance> result = [];
        foreach (var comment in comments)
        {
            List<LocatedAnnotation> parsed = Markup.Parse(comment.Content, comment.Start, comment.End);
            List<InstanceAnnotation> instances = parsed.Select(a => a.Declaration).OfType<InstanceAnnotation>().ToList();
            if (instances.Count == 0) continue;
            if (parsed.Count != instances.Count)
                throw new InputException(ErrorCode.InvalidAttachment,
                    "A Veil instance comment must contain only instance annotations.");
            NativeDeclarationSpan state = states.FirstOrDefault(d => d.Start >= comment.End &&
                Markup.OnlyTrivia(text, comment.End, d.Start, comments))
                ?? throw new InputException(ErrorCode.InvalidAttachment,
                    "A Veil instance must immediately precede a native state declaration: " + path);
            foreach (InstanceAnnotation instance in instances)
            {
                if (instance.Model != state.Endpoint.Name)
                    throw new InputException(ErrorCode.InvalidAttachment,
                        "A Veil instance must name its native state field.");
                result.Add(new(instance, state));
            }
        }
        if (result.GroupBy(i => i.Instance.Id, StringComparer.Ordinal).Any(g => g.Count() != 1) ||
            result.GroupBy(i => i.State.Endpoint.Name, StringComparer.Ordinal).Any(g => g.Count() != 1))
            throw new InputException(ErrorCode.DuplicateBinding, "Veil primitive instances require unique IDs and state fields.");
        return result;
    }
}
