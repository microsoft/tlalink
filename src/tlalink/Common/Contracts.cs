using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TlaLink.Tests")]

namespace TlaLink;

public sealed class InputException(string message) : Exception(message)
{
    public ErrorCode? Code { get; }

    public InputException(ErrorCode code, string message) : this($"{code.Id()}: {message}")
    {
        Code = code;
    }
}

public sealed record Place(string Path, int Line, int EndLine, int Column = 1);
[method: JsonConstructor]
public sealed record Issue(string Code, string Severity, string Message, Place? Location = null)
{
    public Issue(ErrorCode code, string message, Place? location = null)
        : this(code.Id(), code.Severity(), message, location) { }

    public bool Is(params ErrorCode[] codes) => codes.Any(code => Code == code.Id());
}
public sealed record Tag(string Kind, string Identity, Dictionary<string, string> Options, int Start, int End);
public sealed record Endpoint(string Name, string Scope, string Kind, Place Location, string Source);
public sealed record Boundary(string Kind, string Text, Place Location);
public sealed record Access(string Name, string Symbol, string Expression, string Mode, Place Location);
public sealed record Link(string Key, string Identity, string Kind, string Model, Endpoint Implementation,
    Endpoint Specification, BindAnnotation Binding, CaptureAnnotation? Capture, List<string> Locks,
    List<Boundary> Boundaries, List<Access> CandidateAccesses, List<string> Questions)
{
    public string Assessment => "unreviewed";
    public string Atomicity => "not-established";
}

public sealed record Packet
{
    [JsonConstructor]
    public Packet(string command) => Command = command;

    [JsonRequired]
    public int SchemaVersion { get; init; } = Schema.Version;
    [JsonRequired]
    public string Kind { get; init; } = "source-review";
    public string Command { get; init; }
    public string LinksStatus { get; set; } = "incomplete";
    public string CoverageStatus => "requires-agent-review";
    public string ConformanceStatus { get; set; } = "not-run";
    public List<Issue> Diagnostics { get; init; } = [];
    public List<Link> Links { get; set; } = [];
    public List<Endpoint> Inventory { get; init; } = [];
    public List<SourceDisposition> Dispositions { get; init; } = [];
    public List<OmissionRuleMatch> OmissionMatches { get; init; } = [];
    public List<SourceLinkDeclaration> SourceBindings { get; init; } = [];
    public List<string> SelectedTargets { get; init; } = [];
    public Dictionary<string, string> Fingerprints { get; init; } = new(FilePaths.Comparer);
    public List<string> Uncertainties { get; init; } = [
        "Roslyn resolves only the supplied sources, references and preprocessor symbols.",
        "A symbol binding, lock or annotation does not prove atomicity or refinement.",
        "Observed trace inclusion does not prove all C# executions or temporal progress.",
        "External calls, callbacks, reflection and runtime behavior retain explicit proof obligations."
    ];
}

public static class Files
{
    internal static Func<string, string?>? ImmutableToolHashLookup { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static string Hash(string path)
    {
        if (ImmutableToolHashLookup?.Invoke(FilePaths.Full(path)) is string cached) return cached;
        return HashUncached(path);
    }

    // Scanners and indexers can briefly hold freshly written files open, which makes renaming their directory
    // fail with access denied. Retries stop once the destination exists, because the rename cannot succeed then.
    internal static void MoveDirectory(string source, string destination, int attempts)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < attempts &&
                !Directory.Exists(destination) && !File.Exists(destination))
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }

    internal static string HashUncached(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
    public static void RequireSchema(JsonElement root, string kind)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("schema_version", out JsonElement version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int number) || number != Schema.Version ||
            !root.TryGetProperty("kind", out JsonElement discriminator) || discriminator.ValueKind != JsonValueKind.String || discriminator.GetString() != kind)
            throw new InputException($"Unsupported document version or kind; expected schema {Schema.Version} {kind}.");
    }

    public static string HashText(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    // Hashes a text file listed by a document under that document's normalized_line_hashing setting
    // (requirements, source-preparation manifests, LeanCIL configs, review decisions and evidence reports).
    // When the setting is false the raw bytes are hashed; when true, CR LF, lone CR and LF line breaks are each
    // hashed as one LF so the hash does not depend on checkout line endings. Run, preparation and archive
    // evidence, and tool pins, stay raw.
    public static string HashTextFile(string path, bool normalizedLineHashing)
    {
        if (!normalizedLineHashing) return Hash(path);
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 0, FileOptions.SequentialScan);
        return HashTextStream(stream, 64 * 1024);
    }

    // Text hash of a file whose raw hash was taken earlier in the same operation. Without normalized line
    // hashing that raw hash is the result. Otherwise the raw hash is checked after the text hash is computed,
    // so the text hash cannot describe bytes other than those already validated.
    public static string HashTextFile(string path, bool normalizedLineHashing, string rawSha256)
    {
        if (!normalizedLineHashing) return rawSha256;
        string text = HashTextFile(path, normalizedLineHashing: true);
        if (!Hash(path).Equals(rawSha256, StringComparison.OrdinalIgnoreCase))
            throw new InputException($"Input changed between parser invocations: {path}");
        return text;
    }

    // Review-decision fingerprints also pin binary support inputs (the TLA+ JAR, TlaLink.dll and reference
    // assemblies). Entries with these extensions are hashed raw regardless of the review's normalized_line_hashing.
    private static readonly HashSet<string> BinaryExtensions =
        new([".dll", ".exe", ".jar", ".winmd", ".so", ".dylib"], StringComparer.OrdinalIgnoreCase);

    public static bool ReviewNormalizesLines(string path, bool normalizedLineHashing) =>
        normalizedLineHashing && !BinaryExtensions.Contains(Path.GetExtension(path));

    // Hashes CR LF, lone CR and LF line breaks each as one LF.
    internal static string HashTextStream(Stream stream, int chunkSize)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            bool afterCr = false;
            for (int read; (read = stream.Read(buffer, 0, chunkSize)) > 0;)
                afterCr = AppendLf(hash, buffer.AsSpan(0, read), afterCr);
            return FinishText(hash);
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal static string HashTextBytes(ReadOnlySpan<byte> bytes)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendLf(hash, bytes, afterCr: false);
        return FinishText(hash);
    }

    // Each CR is hashed as LF and an LF directly following a CR is skipped. Returns whether the chunk ends with CR,
    // so that an LF starting the next chunk is skipped as the second half of a CR LF pair spanning both chunks.
    private static bool AppendLf(IncrementalHash hash, ReadOnlySpan<byte> chunk, bool afterCr)
    {
        if (chunk.IsEmpty) return afterCr;
        if (afterCr && chunk[0] == (byte)'\n') chunk = chunk[1..];
        if (chunk.IsEmpty) return false;
        bool endsWithCr = chunk[^1] == (byte)'\r';
        for (int index = chunk.IndexOf((byte)'\r'); index >= 0; index = chunk.IndexOf((byte)'\r'))
        {
            hash.AppendData(chunk[..index]);
            hash.AppendData("\n"u8);
            chunk = chunk[(index + 1)..];
            if (!chunk.IsEmpty && chunk[0] == (byte)'\n') chunk = chunk[1..];
        }
        hash.AppendData(chunk);
        return endsWithCr;
    }

    private static string FinishText(IncrementalHash hash) =>
        Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();

    public static string Read(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return Decode(bytes);
    }

    public static string ReadPinned(string path, Dictionary<string, string> pins)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Pin(pins, path, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        return Decode(bytes);
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }))
            return new UnicodeEncoding(false, true, true).GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }))
            return new UnicodeEncoding(true, true, true).GetString(bytes, 2, bytes.Length - 2);
        int skip = bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0;
        return new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
    }

    internal static byte[] EncodeLike(string text, byte[] original)
    {
        Encoding encoding = original.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }) ? new UnicodeEncoding(false, true, true) :
            original.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }) ? new UnicodeEncoding(true, true, true) :
            new UTF8Encoding(original.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }), true);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
    }

    public static List<string> Discover(IEnumerable<string> inputs, string extension)
    {
        HashSet<string> result = new(FilePaths.Comparer);
        EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string input in inputs)
        {
            string path = FilePaths.Full(input);
            if (Directory.Exists(path))
            {
                foreach (string file in Directory.EnumerateFiles(path, "*" + extension, options))
                    result.Add(FilePaths.Full(file));
            }
            else if (File.Exists(path) && Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
                result.Add(path);
            else
                throw new InputException($"Expected an existing {extension} file or directory: {path}");
            if (result.Count > 1000) throw new InputException("Scope exceeds 1000 files; supply narrower inputs.");
        }
        if (result.Count == 0) throw new InputException($"No {extension} files in explicit scope.");
        return result.Order(FilePaths.Comparer).ToList();
    }

    public static void Pin(Dictionary<string, string> pins, string key, string value)
    {
        if (pins.TryGetValue(key, out string? previous) && previous != value)
            throw new InputException($"Input changed between parser invocations: {key}");
        pins[key] = value;
    }

    public static void WriteNew(string path, object value)
    {
        path = FilePaths.Full(path);
        // Output files are new by contract, but their containing directory need not exist yet.
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(file, value, Json);
            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static Place At(string path, string text, int start, int end)
    {
        int line = 1, column = 1, endLine = 1;
        for (int i = 0; i < Math.Min(end, text.Length); i++)
        {
            if (text[i] == '\n') endLine++;
            if (i < start)
            {
                if (text[i] == '\n') { line++; column = 1; }
                else column++;
            }
        }
        return new(path, line, endLine, column);
    }
}
