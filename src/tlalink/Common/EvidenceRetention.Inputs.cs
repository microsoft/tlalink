using System.Security.Cryptography;

namespace TlaLink;

public static partial class EvidenceGarbageCollection
{
    // Review decisions with normalized_line_hashing record line-break-normalized hashes, while other consumers
    // record raw hashes, so a requested normalized hash is computed from the same open handle.
    private static (string Hash, string? Normalized, string Resolved) ReadInput(string path, bool normalized = false)
    {
        if (!OperatingSystem.IsWindows()) NoLinks(path);
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string resolved = OperatingSystem.IsWindows() ? DirectoryLeases.FinalPath(input.SafeFileHandle) : path;
        NoLinks(resolved);
        string hash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        if (!normalized) return (hash, null, resolved);
        input.Position = 0;
        return (hash, Files.HashTextStream(input, 64 * 1024), resolved);
    }
}
