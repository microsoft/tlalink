using System.Text.Json;
using System.Text.Json.Serialization;
using TlaLink.Runtime;

namespace TlaLink;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record Observation(string Id, string Operator, string Type, [property: JsonRequired] int Arity = 0);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EventBinding(string Model, string Step, string Operator, int Arity, string Point,
    string Classification, List<Observation> Observations, [property: JsonRequired] bool Entity = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? ArgumentTypes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<StateObservation>? States = null)
{
    [JsonRequired]
    public string Binding { get; init; } = "";
}
/// <summary>A lock-consistent primitive snapshot after a bound site, not necessarily its exact post-state under interference.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StateObservation(string Instance, string KindInstance, string Model, List<StateObservationField> Fields);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StateObservationField(string Name, string Type);

public sealed record TraceValidationInvocation(string Executable, string[] Arguments, string WorkingDirectory);

public sealed record TraceValidationMapping(string Init, string Next, List<string> Hidden);

public sealed record TraceValidationResult(int SchemaVersion, string Kind, string Command, string Status,
    int EventCount, string BindingId, int ExitCode, bool TimedOut, TlcResources? RequestedResources, TlcResources Resources,
    int TimeoutSeconds, TraceValidationInvocation Invocation, TraceValidationMapping Mapping, List<Issue> Diagnostics,
    string WrapperSHA256, string ConfigSHA256, Dictionary<string, string> Fingerprints, string LogSHA256, string Scope)
    : IAnalysisResult, IInputEvidence;

public static class TraceDocuments
{
    private static readonly JsonSerializerOptions Json = new(Files.Json) { AllowDuplicateProperties = false };

    public static TraceEnvelope Read(string path)
    {
        TraceEnvelope trace = JsonSerializer.Deserialize<TraceEnvelope>(Files.Read(path), Json)
            ?? throw new InputException(ErrorCode.InvalidTrace, "Invalid trace envelope.");
        if (trace.SchemaVersion != Schema.Version || trace.Kind != "trace")
            throw new InputException(ErrorCode.InvalidTrace, $"Unsupported document version or kind; expected schema {Schema.Version} trace.");
        if (trace.Events.Any(entry => entry is null) || trace.Binaries.Values.Any(hash => hash is null))
            throw new InputException(ErrorCode.InvalidTrace, "Trace events and binary hashes cannot be null.");
        return trace;
    }
}
