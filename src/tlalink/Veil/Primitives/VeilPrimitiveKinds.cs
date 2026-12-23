using System.Text.Json;

namespace TlaLink;

internal sealed record VeilKindOperator(string Name, string Type, List<string> References, List<string> Axioms);
internal sealed record VeilKindIndex(string Kind, List<VeilKindOperator> Operators, List<string> Imports,
    List<string> Closure);
internal sealed record VeilModuleDeclaration(string Name, List<string> Axioms);
internal sealed record VeilModuleAudit(string Module, List<VeilModuleDeclaration> Declarations);

internal static class VeilPrimitiveKinds
{
    internal static string LibraryDirectory => Path.Combine(AppContext.BaseDirectory, "veil-primitives");

    private static string Diagnostic(string directory, string label)
    {
        string log = Path.Combine(directory, label + ".log");
        if (!File.Exists(log)) return "Native process did not produce a log.";
        return File.ReadLines(log).FirstOrDefault(line => line.Contains(": error", StringComparison.Ordinal) ||
            line.StartsWith("error:", StringComparison.Ordinal))?.Trim() ?? "Native process failed without a diagnostic.";
    }

    internal static string Module(string manifestPath, PrimitiveManifest manifest)
    {
        string path;
        if (manifest.PrimitiveKind == "custom")
        {
            if (manifest.Module is not string module ||
                !Path.GetExtension(module).Equals(".lean", StringComparison.OrdinalIgnoreCase))
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "A custom Veil primitive requires an explicitly selected .lean module.");
            path = FilePaths.Full(module, Path.GetDirectoryName(manifestPath)!);
        }
        else
        {
            string name = "TlaLink" + string.Concat(manifest.PrimitiveKind.Split('-')
                .Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            path = Path.Combine(LibraryDirectory, name + ".lean");
        }

        if (!File.Exists(path))
            throw new InputException(ErrorCode.WorkflowPrerequisiteMissing, "Veil primitive kind module is missing: " + path);
        return path;
    }

    internal static List<string> Operators(PrimitiveManifest manifest)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        if (manifest.PrimitiveKind != "custom") names.Add("initial");
        foreach (PrimitiveOperation operation in manifest.Operations)
        {
            foreach (string name in (operation.Actions ?? []).Select(a => a.TrimEnd('?'))
                .Concat(operation.Fails ?? [])
                .Concat(new[] { operation.Wait, operation.Precondition }.OfType<string>()))
            {
                names.Add(manifest.PrimitiveKind == "custom" ? name : char.ToLowerInvariant(name[0]) + name[1..]);
            }
        }
        if (manifest.StateMapping != null)
            foreach (string field in manifest.StateMapping.Keys)
                names.Add(manifest.PrimitiveKind is "register" or "latch" or "once" ? "view" :
                    "view" + char.ToUpperInvariant(field[0]) + field[1..]);
        return names.Order(StringComparer.Ordinal).ToList();
    }

    internal static List<string> Dependencies(SelectedPrimitive item, IEnumerable<SelectedPrimitive> selected)
    {
        Dictionary<string, SelectedPrimitive> byId = selected.ToDictionary(p => p.Primitive.Id, StringComparer.Ordinal);
        List<string> result = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (!visited.Add(id)) return;
            SelectedPrimitive dependency = byId.TryGetValue(id, out var found) ? found :
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Missing Veil primitive kind dependency: " + id);
            foreach (string nested in dependency.Primitive.DependsOn ?? []) Visit(nested);
            result.Add(dependency.Module);
        }
        foreach (string id in item.Primitive.DependsOn ?? []) Visit(id);
        return result;
    }

    internal static List<string> Prepare(string scope, IEnumerable<string> ids, string work,
        Dictionary<string, string> pins, IEnumerable<string>? importedSources = null)
    {
        List<string> requested = ids.ToList();
        List<SelectedPrimitive> selected = requested.Count == 0 ? [] : Primitives.SelectVeilScope(scope, requested);
        Dictionary<string, SelectedPrimitive> byId = selected.ToDictionary(p => p.Primitive.Id, StringComparer.Ordinal);
        List<SelectedPrimitive> ordered = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        void Visit(SelectedPrimitive primitive)
        {
            if (!visited.Add(primitive.Primitive.Id)) return;
            foreach (string dependency in primitive.Primitive.DependsOn ?? [])
                Visit(byId[dependency]);
            ordered.Add(primitive);
        }
        foreach (SelectedPrimitive primitive in selected) Visit(primitive);
        HashSet<string> names = new(StringComparer.Ordinal);
        Directory.CreateDirectory(work);
        foreach (SelectedPrimitive item in ordered)
        {
            string name = Path.GetFileNameWithoutExtension(item.Module);
            if (!names.Add(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "Veil primitive modules require distinct Lean module names.");
            foreach (string input in Primitives.Inputs(item)) Files.Pin(pins, input, Files.Hash(input));
            string copy = Path.Combine(work, name + ".lean");
            File.Copy(item.Module, copy);
            if (Files.Hash(copy) != pins[item.Module])
                throw new InputException(ErrorCode.WorkflowInputChanged, "Veil primitive changed while preparing its native copy.");
        }
        List<string> modules = ordered.Select(p => Path.GetFileNameWithoutExtension(p.Module)).ToList();
        foreach (string source in importedSources ?? [])
        {
            string path = FilePaths.Full(source);
            string name = Path.GetFileNameWithoutExtension(path);
            if (!Path.GetExtension(path).Equals(".lean", StringComparison.OrdinalIgnoreCase) ||
                !names.Add(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "Veil imported modules must be unique explicit .lean files with Lean module names.");
            Files.Pin(pins, path, Files.Hash(path));
            string copy = Path.Combine(work, name + ".lean");
            File.Copy(path, copy);
            if (Files.Hash(copy) != pins[path])
                throw new InputException(ErrorCode.WorkflowInputChanged, "Veil import changed while preparing its native copy.");
            modules.Add(name);
        }
        if (names.Count > 0)
            File.WriteAllText(Path.Combine(work, "primitive-modules.txt"),
                string.Join("\n", modules) + "\n");
        return modules;
    }

    internal static VeilPrimitiveNative IndexModel(string work, int timeout, Dictionary<string, string> pins)
    {
        string bridge = Path.Combine(AppContext.BaseDirectory, "InstanceIndexBridge.lean");
        Files.Pin(pins, bridge, Files.Hash(bridge));
        string driver = Path.Combine(work, "Model.lean");
        string text = Files.Read(driver);
        int end = text.LastIndexOf("\nend ", StringComparison.Ordinal);
        if (end < 0)
            throw new InputException(ErrorCode.InvalidWorkflowInput, "Veil primitive instance index requires a complete model.");
        File.WriteAllText(driver, text[..end] + "\n" + Files.ReadPinned(bridge, pins) + text[end..]);
        string host = ProjectWorkflow.Executable(OperatingSystem.IsWindows() ? "wsl" : "bash");
        List<string> args = OperatingSystem.IsWindows() ? ["-d", "Ubuntu", "--exec", "bash", "veil.sh", "index"] :
            ["veil.sh", "index"];
        var run = ProjectWorkflow.Invoke(host, args, work, timeout, "primitive-index", allowFailure: true);
        string output = Path.Combine(work, "primitive-native.json");
        if (run.ExitCode != 0 || !File.Exists(output))
            throw new InputException(ErrorCode.WorkflowStageFailed,
                "Veil primitive instance declarations did not elaborate: " + Diagnostic(work, "primitive-index"));
        return ProjectInputs.Read<VeilPrimitiveNative>(output);
    }

    internal static bool ValidateArchive(string scopePath, CorrespondenceConfiguration scope, FormalTarget target, VeilNative native,
        Dictionary<string, string> pins, Func<string, string> input, Func<string, string> artifact)
    {
        List<string> files = scope.Synchronization?.Primitives ?? [];
        if (files.Count == 0 && target.Inputs.Count == 1)
            return true;
        Dictionary<string, (PrimitiveManifest Manifest, string Module, string Source)> selected = new(StringComparer.Ordinal);
        foreach (string relative in files)
        {
            string manifestPath = FilePaths.Full(relative, Path.GetDirectoryName(scopePath)!);
            PrimitiveManifest manifest = ProjectInputs.Read<PrimitiveManifest>(input(manifestPath));
            Primitives.Validate(manifest);
            foreach (string sourceFile in manifest.Sources)
            {
                string sourcePath = FilePaths.Full(sourceFile, Path.GetDirectoryName(manifestPath)!);
                if (!pins.ContainsKey(sourcePath)) return false;
                _ = input(sourcePath);
            }
            string name = manifest.PrimitiveKind == "custom" ?
                Path.GetFileNameWithoutExtension(manifest.Module!) :
                "TlaLink" + string.Concat(manifest.PrimitiveKind.Split('-')
                    .Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            string[] sources = manifest.Module is string module ?
                [FilePaths.Full(module, Path.GetDirectoryName(manifestPath)!)] :
                pins.Keys.Where(p => FilePaths.IsAbsolute(p) && Path.GetFileName(p) == name + ".lean" &&
                    Path.GetFileName(Path.GetDirectoryName(p)) == "veil-primitives").ToArray();
            if (sources.Length != 1 || !selected.TryAdd(manifest.Id, (manifest, name, sources[0])) ||
                !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                return false;
        }
        List<string> ordered = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (!visited.Add(id)) return;
            if (!selected.TryGetValue(id, out var entry))
                throw new InputException(ErrorCode.InvalidWorkflowInput, "Archived Veil primitive dependency is missing.");
            foreach (string dependency in entry.Manifest.DependsOn ?? []) Visit(dependency);
            ordered.Add(entry.Module);
        }
        foreach (string id in selected.Keys.Order(StringComparer.Ordinal)) Visit(id);
        List<(string Module, string Source)> imports = [];
        foreach (string relative in target.Inputs.Skip(1))
        {
            string source = FilePaths.Full(relative, Path.GetDirectoryName(scopePath)!);
            string name = Path.GetFileNameWithoutExtension(source);
            if (!Path.GetExtension(source).Equals(".lean", StringComparison.OrdinalIgnoreCase) ||
                !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                return false;
            imports.Add((name, source));
            ordered.Add(name);
        }
        if (ordered.Distinct(StringComparer.Ordinal).Count() != ordered.Count ||
            Files.Read(artifact("primitive-modules.txt")) != string.Join("\n", ordered) + "\n" ||
            ordered.Any(name => native.Imports?.Contains(name, StringComparer.Ordinal) != true))
            return false;
        List<VeilKindIndex> indexed = ProjectInputs.Read<List<VeilKindIndex>>(artifact("kind-indexes.json"));
        if (indexed.Count != selected.Count || indexed.Select(i => i.Kind).Order(StringComparer.Ordinal)
            .SequenceEqual(selected.Values.Select(v => v.Module).Order(StringComparer.Ordinal)) == false ||
            indexed.Any(i => !selected.Values.Any(v => v.Module == i.Kind && i.Operators.Select(o => o.Name)
                .SequenceEqual(Operators(v.Manifest).Select(op => i.Kind + "." + op))) ||
                i.Operators.Any(o => string.IsNullOrWhiteSpace(o.Type) ||
                    o.Axioms.Any(ax => ax is not ("propext" or "Classical.choice" or "Quot.sound"))) ||
                !i.Imports.Contains(i.Kind, StringComparer.Ordinal)))
            return false;
        foreach (var entry in selected.Values)
        {
            if (Files.Read(input(entry.Source)) != Files.Read(artifact(entry.Module + ".lean")))
                return false;
            _ = artifact(entry.Module + ".olean");
        }
        foreach (var entry in imports)
        {
            if (Files.Read(input(entry.Source)) != Files.Read(artifact(entry.Module + ".lean")))
                return false;
            _ = artifact(entry.Module + ".olean");
        }
        return true;
    }

    internal static VeilKindIndex Index(string module, List<string> operators, int timeout,
        Dictionary<string, string> pins, IReadOnlyList<string>? dependencies = null)
    {
        VeilBackend.PinTools(pins, timeout);
        string bridge = Path.Combine(AppContext.BaseDirectory, "KindIndexBridge.lean");
        Files.Pin(pins, module, Files.Hash(module));
        Files.Pin(pins, bridge, Files.Hash(bridge));
        string directory = Directory.CreateTempSubdirectory("tlalink-veil-kind-").FullName;
        try
        {
            string name = Path.GetFileNameWithoutExtension(module);
            string copy = Path.Combine(directory, name + ".lean");
            File.Copy(module, copy);
            if (Files.Hash(copy) != pins[module])
                throw new InputException(ErrorCode.WorkflowInputChanged, "Veil primitive changed while indexing its native copy.");
            if (dependencies is { Count: > 0 })
            {
                HashSet<string> names = new(StringComparer.Ordinal) { name };
                foreach (string dependency in dependencies)
                {
                    string dependencyName = Path.GetFileNameWithoutExtension(dependency);
                    if (!names.Add(dependencyName) ||
                        !System.Text.RegularExpressions.Regex.IsMatch(dependencyName, "^[A-Za-z_][A-Za-z0-9_]*$"))
                        throw new InputException(ErrorCode.InvalidWorkflowInput, "Veil kind dependencies require unique Lean names.");
                    Files.Pin(pins, dependency, Files.Hash(dependency));
                    string staged = Path.Combine(directory, dependencyName + ".lean");
                    File.Copy(dependency, staged);
                    if (Files.Hash(staged) != pins[dependency])
                        throw new InputException(ErrorCode.WorkflowInputChanged, "Veil kind dependency changed while indexing.");
                }
                File.WriteAllText(Path.Combine(directory, "primitive-modules.txt"),
                    string.Join("\n", dependencies.Select(Path.GetFileNameWithoutExtension)) + "\n");
            }
            File.Copy(Path.Combine(AppContext.BaseDirectory, "veil.sh"), Path.Combine(directory, "veil.sh"));
            File.WriteAllText(Path.Combine(directory, "kind-operators.json"), JsonSerializer.Serialize(operators));
            File.WriteAllText(Path.Combine(directory, "Model.lean"),
                "module\npublic import Veil\npublic meta import " + name +
                "\npublic import " + name + "\n\n" + Files.ReadPinned(bridge, pins));
            List<string> args = OperatingSystem.IsWindows()
                ? ["-d", "Ubuntu", "--exec", "bash", "veil.sh", "kind-index", name]
                : ["veil.sh", "kind-index", name];
            string host = ProjectWorkflow.Executable(OperatingSystem.IsWindows() ? "wsl" : "bash");
            var run = ProjectWorkflow.Invoke(host, args, directory, timeout, "kind-index", allowFailure: true);
            string result = Path.Combine(directory, "kind-index.json");
            if (run.ExitCode != 0 || !File.Exists(result))
                throw new InputException(ErrorCode.WorkflowStageFailed,
                    "Veil primitive kind did not elaborate: " + Diagnostic(directory, "kind-index"));
            VeilKindIndex native = ProjectInputs.Read<VeilKindIndex>(result);
            if (native.Kind != name || !native.Operators.Select(o => o.Name)
                    .SequenceEqual(operators.Select(o => name + "." + o)) ||
                native.Operators.Any(o => string.IsNullOrWhiteSpace(o.Type) ||
                    o.Axioms.Any(ax => ax is not ("propext" or "Classical.choice" or "Quot.sound"))) ||
                !native.Imports.Contains(name, StringComparer.Ordinal))
                throw new InputException(ErrorCode.InvalidWorkflowInput,
                    "Veil primitive kind inventory differs from the selected native operators.");
            return native;
        }
        finally
        {
            for (int retry = 0; ; retry++)
                try { Directory.Delete(directory, true); break; }
                catch (IOException) when (OperatingSystem.IsWindows() && retry < 10) { Thread.Sleep(100); }
        }
    }
}
