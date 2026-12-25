using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;

namespace TlaLink;

public static class ProjectEditorSchema
{
    public static int Run(CliOptions options)
    {
        string output = FilePaths.Full(options.Required("output"));
        Files.WriteNew(output, Create());
        ProjectWorkflow.Render(new ProjectSchemaResult(Schema.Version, "project-schema-result", "ready", output), options);
        return 0;
    }

    public static JsonObject Create()
    {
        JsonSerializerOptions options = new(ProjectInputs.Json) {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };
        JsonObject definitions = new();
        (string Name, string Kind, Type Type)[] documents = [
            ("project", "analysis-project", typeof(ProjectAuthoring)),
            ("component", "project-component", typeof(ProjectComponent)),
            ("inputSets", "project-input-sets", typeof(ProjectInputSets)),
            ("executionProfiles", "project-execution-profiles", typeof(ProjectExecutionProfiles)),
            ("correspondenceScope", "correspondence-scope", typeof(CorrespondenceConfiguration)),
            ("primitive", "primitive", typeof(PrimitiveManifest)),
            ("environment", "environment", typeof(EnvironmentManifest)),
            ("leanCil", "leancil-verify", typeof(LeanCilAnalysis))
        ];
        foreach (var document in documents)
        {
            JsonNode schema = options.GetJsonSchemaAsNode(document.Type);
            Rewrite(schema, "#/$defs/" + document.Name);
            JsonObject properties = schema["properties"]!.AsObject();
            properties["schema_version"]!["const"] = Schema.Version;
            properties["kind"]!["const"] = document.Kind;
            if (document.Kind is "analysis-project" or "correspondence-scope")
            {
                properties["annotation_version"]!["const"] = Markup.Version;
                properties["annotation_version"]!.AsObject().Remove("default");
            }
            if (document.Kind == "correspondence-scope")
            {
                // No targets is valid beside a synchronization region.
                properties["targets"]!["minItems"] = 0;
                properties["targets"]!["maxItems"] = 1000;
                properties["omissions"]!["maxItems"] = 1000;
            }
            definitions[document.Name] = schema;
        }
        return new JsonObject {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = "TlaLink project authoring",
            ["description"] = "Explicit component composition; paths are relative to their declaring document. Expansion is structural, not checker readiness or acceptance.",
            ["oneOf"] = new JsonArray(documents.Select(d => (JsonNode)new JsonObject {
                ["$ref"] = "#/$defs/" + d.Name
            }).ToArray()),
            ["$defs"] = definitions
        };
    }

    private static void Rewrite(JsonNode node, string prefix)
    {
        if (node is JsonObject obj)
        {
            if (obj["$ref"] is JsonValue reference && reference.TryGetValue(out string? value) && value.StartsWith('#'))
                obj["$ref"] = prefix + value[1..];
            if (obj["properties"] is JsonObject properties)
            {
                if (properties.ContainsKey("language_version") && properties.ContainsKey("target_framework"))
                {
                    properties["language_version"]!["enum"] = new JsonArray("8", "14");
                    properties["framework_references"]!["enum"] = new JsonArray("implicit", "explicit");
                }
                if (properties.ContainsKey("language") && properties.ContainsKey("inputs") &&
                    properties.ContainsKey("required_bindings"))
                {
                    properties["language"]!["enum"] = new JsonArray("tla", "dafny", "p", "veil", "lean");
                    properties["inputs"]!["minItems"] = 1;
                    properties["inputs"]!["maxItems"] = 1000;
                    properties["inputs"]!["uniqueItems"] = true;
                    obj["allOf"] = new JsonArray(new JsonObject {
                        ["if"] = new JsonObject {
                            ["properties"] = new JsonObject { ["language"] = new JsonObject { ["const"] = "tla" } },
                            ["required"] = new JsonArray("language")
                        },
                        ["then"] = new JsonObject {
                            ["required"] = new JsonArray("required_bindings"),
                            ["properties"] = new JsonObject {
                                ["inputs"] = new JsonObject { ["maxItems"] = 1 },
                                ["required_bindings"] = new JsonObject {
                                    ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 1000, ["uniqueItems"] = true
                                }
                            }
                        },
                        ["else"] = new JsonObject {
                            ["properties"] = new JsonObject {
                                ["required_bindings"] = new JsonObject { ["type"] = "null" },
                                ["hidden_actions"] = new JsonObject { ["type"] = "null" }
                            }
                        }
                    });
                }
                if (properties["timeout_seconds"] is JsonObject timeout)
                {
                    timeout["minimum"] = 1;
                    timeout["maximum"] = ProjectWorkflow.MaxStageTimeoutSeconds;
                }
                if (properties["primitives"] is JsonObject primitives)
                {
                    // A synchronization declaration may list no primitives beside a region.
                    primitives["minItems"] = properties.ContainsKey("region") ? 0 : 1;
                    primitives["maxItems"] = 1000;
                }
                if (properties.ContainsKey("region") && properties.ContainsKey("locks"))
                    foreach (string list in new[] { "region", "environments", "locks", "spawns", "waits" })
                    {
                        // Optional lists may be empty; only an explicit region needs a file.
                        properties[list]!["minItems"] = list == "region" ? 1 : 0;
                        properties[list]!["maxItems"] = 1000;
                    }
                if (properties.ContainsKey("site") && properties.ContainsKey("disposition"))
                    properties["disposition"]!["enum"] = new JsonArray(SynchronizationRegion.SpawnDispositions.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                if (properties.ContainsKey("site") && properties.ContainsKey("kind") && !properties.ContainsKey("disposition"))
                    properties["kind"]!["enum"] = new JsonArray(SynchronizationRegion.WaitKinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                if (properties.ContainsKey("environment_kind"))
                {
                    properties["environment_kind"]!["enum"] = new JsonArray(Environments.Kinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                    properties["types"]!["minItems"] = 1;
                    properties["types"]!["maxItems"] = 100;
                    properties["types"]!["uniqueItems"] = true;
                    properties["operations"]!["minItems"] = 1;
                    properties["operations"]!["maxItems"] = 1000;
                    properties["obligations"]!["minItems"] = 1;
                    properties["obligations"]!["maxItems"] = 100;
                    properties["evidence"]!["maxItems"] = 100;
                    properties["evidence"]!["uniqueItems"] = true;
                }
                if (properties.ContainsKey("primitive_kind") && properties.ContainsKey("operations"))
                {
                    properties["primitive_kind"]!["enum"] = new JsonArray(Primitives.Kinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                    properties["sources"]!["maxItems"] = 1000;
                    properties["sources"]!["uniqueItems"] = true;
                    properties["operations"]!["minItems"] = 1;
                    properties["operations"]!["maxItems"] = 1000;
                    properties["limits"]!["minItems"] = 1;
                    properties["depends_on"]!["uniqueItems"] = true;
                    properties["guarantees"]!["uniqueItems"] = true;
                    properties["guarantees"]!["items"] = new JsonObject {
                        ["enum"] = new JsonArray(Primitives.Guarantees.Select(g => (JsonNode?)JsonValue.Create(g)).ToArray())
                    };
                }
                if (properties.ContainsKey("member") && properties.ContainsKey("role"))
                    properties["role"]!["enum"] = new JsonArray((properties.ContainsKey("lock_safe") ? Environments.Roles : Primitives.Roles)
                        .Select(r => (JsonNode?)JsonValue.Create(r)).ToArray());
                if (properties.ContainsKey("scope") && properties.ContainsKey("ids"))
                {
                    properties["ids"]!["minItems"] = 1;
                    properties["ids"]!["maxItems"] = 1000;
                    properties["ids"]!["uniqueItems"] = true;
                }
                if (properties.ContainsKey("timeout_seconds") && properties["kind"] is JsonObject kind)
                    kind["enum"] = new JsonArray(ProjectInputs.StageKinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
                if (properties["workers"] is JsonObject workers)
                {
                    workers["minimum"] = 1;
                    workers["maximum"] = 64;
                }
                if (properties["max_heap_mib"] is JsonObject heap)
                {
                    heap["minimum"] = 128;
                    heap["maximum"] = 65536;
                }
                if (properties["id"] is JsonObject id)
                {
                    id["pattern"] = "^[A-Za-z0-9_.-]{1,100}$";
                    id["not"] = new JsonObject { ["enum"] = new JsonArray(".", "..") };
                }
                if (properties.ContainsKey("bindings") && properties.ContainsKey("profile"))
                {
                    obj["oneOf"] = new JsonArray(
                        new JsonObject {
                            ["required"] = new JsonArray("profile"),
                            ["properties"] = new JsonObject {
                                ["profile"] = new JsonObject { ["type"] = "string" },
                                ["timeout_seconds"] = new JsonObject { ["type"] = "null" },
                                ["resources"] = new JsonObject { ["type"] = "null" }
                            }
                        },
                        new JsonObject {
                            ["required"] = new JsonArray("timeout_seconds"),
                            ["properties"] = new JsonObject {
                                ["timeout_seconds"] = new JsonObject { ["type"] = "integer" },
                                ["profile"] = new JsonObject { ["type"] = "null" }
                            }
                        });
                }
            }
            foreach (var entry in obj.ToArray())
                if (entry.Value != null) Rewrite(entry.Value, prefix);
        }
        else if (node is JsonArray array)
            foreach (JsonNode? item in array)
                if (item != null) Rewrite(item, prefix);
    }
}
