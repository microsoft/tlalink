using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static TlaLink.SynchronizationGuarantees;

namespace TlaLink;

public static partial class SynchronizationRegion
{
    private sealed record VeilModel(FormalTarget Target, List<FormalLinkDeclaration> Binds,
        List<VeilPrimitiveInstance> Instances, List<ExcludeAnnotation> Exclusions, VeilPrimitiveNative Native);
    private sealed record VeilDeclaredInstance(VeilModel Model, VeilPrimitiveInstance Declaration,
        string Kind, bool Valid);

    private sealed partial class Analysis
    {
        private RegionCoverage VeilInstances()
        {
            const string boundary = "Region sites and fields are compiler-resolved; Veil state types, imports and " +
                "action references are Lean-elaborated. A referenced kind helper does not prove its guard, arguments, " +
                "order, C# refinement, progress or complete runtime coverage.";
            List<VeilModel> models = [];
            foreach (FormalTarget target in config.Targets.Where(t => t.Language == "veil"))
            {
                string work = Directory.CreateTempSubdirectory("tlalink-veil-region-").FullName;
                try
                {
                    List<string> ids = primitives.Select(p => p.Manifest.Id).ToList();
                    List<SelectedPrimitive> kinds = ids.Count == 0 ? [] : Primitives.SelectVeilScope(scope, ids);
                    foreach (SelectedPrimitive kind in kinds)
                        _ = VeilPrimitiveKinds.Index(kind.Module, VeilPrimitiveKinds.Operators(kind.Primitive),
                            timeout, pins, VeilPrimitiveKinds.Dependencies(kind, kinds));
                    List<string> modules = VeilPrimitiveKinds.Prepare(scope, ids, work, pins, target.Inputs.Skip(1));
                    string path = target.Inputs[0];
                    NativeLinkIndex index = VeilBackend.Index(path, work, timeout, pins);
                    VeilPrimitiveNative native = VeilPrimitiveKinds.IndexModel(work, timeout, pins);
                    if (modules.Any(m => !native.Imports.Contains(m, StringComparer.Ordinal)) ||
                        native.Imports.Any(m => m is not ("Init" or "Veil") && !modules.Contains(m, StringComparer.Ordinal)))
                        throw new InputException(ErrorCode.InvalidWorkflowInput,
                            "Veil model imports differ from its explicitly selected native modules.");
                    string text = Files.Read(path);
                    List<(int Start, int End, string Content)> comments = Links.Comments(text, "veil");
                    List<ExcludeAnnotation> exclusions = comments.SelectMany(c => Markup.Parse(c.Content, c.Start, c.End))
                        .Select(c => c.Declaration).OfType<ExcludeAnnotation>()
                        .Where(e => e.Source != null && e.From.Contains(target.Id, StringComparer.Ordinal)).ToList();
                    models.Add(new(target, index.Declarations.Where(b => Markup.Name(b.Binding.Id).Alias == target.Id).ToList(),
                        VeilPrimitiveInstances.Parse(path, text, index.Spans), exclusions, native));
                }
                catch (InputException error)
                {
                    Incomplete("Veil target " + target.Id + " did not resolve for primitive checks: " + error.Message);
                }
                finally
                {
                    for (int retry = 0; ; retry++)
                        try { Directory.Delete(work, true); break; }
                        catch (IOException) when (OperatingSystem.IsWindows() && retry < 10) { Thread.Sleep(100); }
                }
            }
            List<(SyntaxNode Node, ExcludeAnnotation Exclusion)> exclusionsByNode = [];
            List<(VeilModel Model, FormalLinkDeclaration Bind, SyntaxNode Node)> binds = [];
            foreach (VeilModel model in models)
            {
                foreach (ExcludeAnnotation exclusion in model.Exclusions)
                    if (Select(exclusion.Source!) is { } node) exclusionsByNode.Add((node, exclusion));
                foreach (FormalLinkDeclaration bind in model.Binds.Where(b => b.Binding.Source != null))
                    if (Select(bind.Binding.Source!) is { } node) binds.Add((model, bind, node));
            }
            bool FieldExcluded(IFieldSymbol field) => exclusionsByNode.Any(e => field.DeclaringSyntaxReferences.Any(r =>
                r.SyntaxTree == e.Node.SyntaxTree && e.Node.Span.Contains(r.Span)));

            Dictionary<IFieldSymbol, List<VeilDeclaredInstance>> declared = new(SymbolEqualityComparer.Default);
            foreach (VeilModel model in models)
                foreach (VeilPrimitiveInstance item in model.Instances)
                {
                    InstanceAnnotation instance = item.Instance;
                    string label = "instance " + instance.Id + " (" + Path.GetFileName(model.Target.Inputs[0]) + ")";
                    List<IFieldSymbol> fields = DocumentationCommentId.GetSymbolsForDeclarationId(instance.Field, compilation)
                        .OfType<IFieldSymbol>().ToList();
                    if (Markup.Name(instance.Id).Alias != model.Target.Id ||
                        model.Binds.Any(b => b.Binding.Id == instance.Id) || fields is not [IFieldSymbol field] ||
                        !InRegion(field) || field.Type is not INamedTypeSymbol type ||
                        !primitiveTypes.TryGetValue(type.OriginalDefinition, out var primitive))
                    {
                        Stale(item.State.Endpoint.Location, label + " must identify a distinct region primitive field.");
                        continue;
                    }
                    field = field.OriginalDefinition;
                    string kind = Path.GetFileNameWithoutExtension(VeilPrimitiveKinds.Module(
                        primitives.Single(p => p.Manifest.Id == primitive.Manifest.Id).Path, primitive.Manifest));
                    bool valid = instance.KindInstance == kind &&
                        model.Native.Imports.Contains(kind, StringComparer.Ordinal) &&
                        model.Native.States.SingleOrDefault(s => s.Name == instance.Model) is { } state &&
                        VeilPrimitiveInstances.TypeMatches(primitive.Manifest, kind, state,
                            instance.Index?.Count ?? 0);
                    if (!valid)
                        Stale(item.State.Endpoint.Location, label + " must identify the imported " + kind +
                            ".State on the annotated model field.");
                    if (!declared.TryGetValue(field, out List<VeilDeclaredInstance>? existing))
                        declared[field] = existing = [];
                    if (existing.Any(d => d.Model == model))
                    {
                        Stale(item.State.Endpoint.Location, label + " duplicates a declaration for " + instance.Field + ".");
                        continue;
                    }
                    existing.Add(new(model, item, kind, valid));
                }

            List<RegionSite> sites = [];
            Dictionary<string, (FormalLinkDeclaration Bind, int Sites, SortedSet<string> Missing)> contracts =
                new(StringComparer.Ordinal);
            foreach (PrimitiveSite site in instanceSites.OrderBy(s => s.Node.SyntaxTree.FilePath, FilePaths.Comparer)
                .ThenBy(s => s.Node.SpanStart))
            {
                List<VeilDeclaredInstance> fieldDeclarations = site.Field == null ? [] :
                    declared.GetValueOrDefault(site.Field) ?? [];
                List<(VeilModel Model, FormalLinkDeclaration Bind, SyntaxNode Node)> covering =
                    binds.Where(b => Covers(b.Node, site.Node) &&
                        fieldDeclarations.Any(d => d.Model == b.Model)).ToList();
                bool excluded = exclusionsByNode.Any(e => Covers(e.Node, site.Node)) ||
                    site.Field != null && FieldExcluded(site.Field);
                string operation = site.Operation.Member + " (" + site.Operation.Role + ") of primitive " +
                    site.Primitive.Id;
                string status = site.Field == null ? excluded ? "excluded" : "unresolved" :
                    covering.Count > 0 ? "bound" : excluded ? "excluded" : "unbound";
                if (status == "unresolved")
                    Report(ErrorCode.UnresolvedInstanceReceiver, site.Node,
                        "unresolved instance receiver: " + operation + " is applied to " + site.Receiver + ".");
                else if (status == "unbound")
                    Report(ErrorCode.UnboundSite, site.Node,
                        "unbound site: " + operation + " on " + Id(site.Field!) + " has no Veil binding or exclusion.");
                else if (status == "bound")
                    foreach (var (model, bind, _) in covering)
                    {
                        VeilDeclaredInstance declaration = fieldDeclarations.First(d => d.Model == model);
                        VeilNativeAction? action = bind.Endpoint.Kind == "action" ?
                            model.Native.Actions.SingleOrDefault(a => a.Name == bind.Endpoint.Name) : null;
                        List<string> missing = !declaration.Valid ? [] : action == null ?
                            [bind.Endpoint.Name + " (native action missing)"] :
                            VeilPrimitiveInstances.MissingReferences(site.Operation, site.Primitive, declaration.Kind, action);
                        if (!contracts.TryGetValue(bind.Binding.Id, out var entry))
                            entry = (bind, 0, new(StringComparer.Ordinal));
                        entry.Sites++;
                        foreach (string name in missing) entry.Missing.Add(name);
                        contracts[bind.Binding.Id] = entry;
                        if (missing.Count != 0)
                            Report(ErrorCode.ContractMismatch, site.Node, "contract mismatch: bind " + bind.Binding.Id +
                                " does not reference " + string.Join(", ", missing) + ".", bind.Binding.Id + "|" +
                                site.Node.SyntaxTree.FilePath + "|" + site.Node.SpanStart);
                    }
                sites.Add(new(site.Field == null ? null : Id(site.Field), site.Operation.Member, site.Operation.Role,
                    site.Receiver, PlaceOf(site.Node), status,
                    covering.Select(c => c.Bind.Binding.Id).Distinct(StringComparer.Ordinal).ToList()));
            }

            List<RegionInstance> instances = [];
            foreach (IFieldSymbol field in InstanceFields())
            {
                string id = Id(field);
                PrimitiveManifest primitive = primitiveTypes[((INamedTypeSymbol)field.Type).OriginalDefinition].Manifest;
                List<VeilDeclaredInstance> entries = declared.GetValueOrDefault(field) ?? [];
                string status = entries.Count > 0 ? "declared" : FieldExcluded(field) ? "excluded" : "undeclared";
                if (status == "undeclared")
                    Report(ErrorCode.UndeclaredInstance, field.DeclaringSyntaxReferences[0].GetSyntax(),
                        "undeclared instance: field " + id + " has no Veil model instance or exclusion.");
                List<RegionSite> own = sites.Where(s => s.Field == id).ToList();
                instances.Add(new(id, primitive.Id, status,
                    entries.Select(e => e.Declaration.Instance.Id).ToList(),
                    own.Count(s => s.Status == "bound"), own.Count(s => s.Status == "excluded"),
                    own.Count(s => s.Status == "unbound")));
            }
            return new(instances, sites, contracts.OrderBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => new RegionContract(c.Key, c.Value.Bind.Endpoint.Name, c.Value.Sites,
                    c.Value.Missing.Count == 0 ? "matched" : "mismatch", [.. c.Value.Missing])).ToList(), boundary);
        }
    }
}
