using System.Text.Json;

namespace TlaLink.Tests;

internal static class VeilKindTests
{
    private sealed record KindCase(string Name, string? Mutant, string Property, string Binding,
        string DefectAction, string Primitive);

    private static readonly KindCase[] Kinds =
    [
        new("Register", "RegisterOverwrite", "firstWritePersists", "register::try-set", "trySet", "register"),
        new("RegisterNat", null, "firstWritePersists", "register-nat::try-set", "", "register-nat"),
        new("Latch", "LatchReopen", "failureStaysFailed", "latch::try-set", "set", "latch"),
        new("Once", "OnceUnpublishedStart", "workNeedsPublication", "once::start", "start", "once"),
        new("RundownGate", "RundownEarlyDrain", "drainIsQuiescent", "rundown::fail", "close", "rundown-gate"),
        new("CountingResource", "CountingDoubleCredit", "boundedCredits", "counting::release", "release", "counting-resource"),
        new("Channel", "ChannelRetainAfterAbort", "abortDiscardsPending", "channel::abort", "abort", "channel"),
        new("CancellationSource", "CancellationAfterDispose", "noCancelAfterDispose", "cancellation::cancel", "cancel", "cancellation-source")
    ];

    internal static void RegisterNative(Action<string, Action> test, string root, string work)
    {
        string fixtures = Path.Combine(root, "tests", "TlaLink.Tests", "Fixtures", "VeilPrimitiveKinds");
        foreach (KindCase kind in Kinds)
        {
            test(kind.Mutant is null
                ? $"Veil {kind.Name} preserves its invariant with Nat register values"
                : $"Veil {kind.Name} preserves its invariant and {kind.Mutant} has a reachable safety counterexample", () =>
            {
                string Check(string module, bool mutant)
                {
                    string label = $"{kind.Name}-{(mutant ? "mutant" : "positive")}";
                    string checkDir = Path.Combine(work, "veil-kinds", label);
                    Directory.CreateDirectory(checkDir);
                    string scope = Path.Combine(checkDir, "scope.json");
                    File.WriteAllText(scope, JsonSerializer.Serialize(new
                    {
                        schema_version = 4,
                        annotation_version = 4,
                        kind = "correspondence-scope",
                        targets = new[]
                        {
                            new
                            {
                                id = kind.Binding.Split("::", StringSplitOptions.None)[0],
                                language = "veil",
                                inputs = new[] { Path.Combine(fixtures, module + ".lean") },
                                required_bindings = new[] { kind.Binding }
                            }
                        },
                        synchronization = new { primitives = new[] { Path.Combine(fixtures, kind.Primitive + ".primitive.json") } }
                    }));
                    string config = Path.Combine(checkDir, "config.json");
                    File.WriteAllText(config, JsonSerializer.Serialize(new
                    {
                        schema_version = 4,
                        kind = "veil-analysis",
                        mode = "model-check",
                        scope,
                        target = kind.Binding.Split("::", StringSplitOptions.None)[0],
                        module,
                        properties = new[] { kind.Property },
                        sources = new[] { Path.Combine(fixtures, "PrimitiveClients.cs") }
                    }));
                    string output = Path.Combine(checkDir, "result");
                    var result = TestCli.Run(["veil", "check", "--annotation-version", "4",
                        "--config", config, "--output", output, "--timeout", "180", "--format", "summary"]);
                    int expected = mutant ? 1 : 0;
                    if (result.Code != expected)
                        throw new InvalidOperationException(
                            $"Expected exit {expected}, got {result.Code}: {result.Json}");
                    CoreTests.Equal(0, TestCli.Run(["veil", "read", "--result",
                        Path.Combine(output, "result.json"), "--current", "true"]).Code);
                    return result.Json;
                }

                using var accepted = JsonDocument.Parse(Check(kind.Name, false));
                CoreTests.Equal(true, accepted.RootElement.GetProperty("search")
                    .GetProperty("explored_states").GetInt64() > 2);

                if (kind.Mutant is null) return;
                using var rejected = JsonDocument.Parse(Check(kind.Mutant, true));
                CoreTests.Equal(true, rejected.RootElement.GetProperty("diagnostics").EnumerateArray()
                    .Any(d => d.GetProperty("code").GetString() == "VL102"));
                CoreTests.Equal(true, rejected.RootElement.GetProperty("search")
                    .GetProperty("trace_states").GetInt32() >= 2);
                CoreTests.Equal(true, rejected.RootElement.GetProperty("steps").EnumerateArray()
                    .Any(step => step.GetProperty("action").GetString() == kind.DefectAction));
            });
        }
    }
}
