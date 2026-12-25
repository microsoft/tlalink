namespace TlaLink;

internal static class RustWorkspace
{
    internal static List<string> Inputs(string manifest, IEnumerable<string> sources, IEnumerable<string>? context, bool requirePresent = true)
    {
        string root = Path.GetDirectoryName(manifest)!;
        List<string> inputs = sources.Concat(context ?? []).Append(manifest)
            .Append(Path.Combine(root, "Cargo.lock")).Distinct(FilePaths.Comparer).ToList();
        foreach (string input in inputs)
        {
            _ = ProjectAcceptance.SafePath(root, Path.GetRelativePath(root, input));
            if (requirePresent && !File.Exists(input))
                throw new InputException(ErrorCode.InvalidExecution, "Explicit Rust workspace input is missing: " + input);
        }
        return inputs;
    }

    internal static void Copy(string manifest, IEnumerable<string> inputs, string workspace,
        Dictionary<string, string> pins)
    {
        string root = Path.GetDirectoryName(manifest)!;
        Directory.CreateDirectory(workspace);
        foreach (string input in inputs)
        {
            string destination = ProjectAcceptance.SafePath(workspace, Path.GetRelativePath(root, input));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(input, destination);
            if (Files.Hash(destination) != pins[input])
                throw new InputException(ErrorCode.InvalidExecution, "Rust workspace input changed while copying: " + input);
        }
    }
}
