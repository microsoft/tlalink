using System.Text;
using TlaLink;

namespace TlaLink.Tests;

public static class CoreTests
{
    public static void Register(Action<string, Action> test, string work)
    {
        CorrespondenceTests.Register(test, work);
        PairedCorrespondenceTests.Register(test, work);
        FormalOwnedLinksTests.RegisterCore(test, work);
        SourcePreparationTests.Register(test, work);
        ActionArgumentTests.Register(test, work);
        AcceptanceSummaryTests.Register(test, work);
        WorkflowFreshnessTests.Register(test, work);
        SourceInventoryTests.Register(test, work);
        SourceSymbolTests.Register(test, work);
        SourceObligationTests.Register(test, work);
        AsyncGateObligationTests.Register(test, work);
        ReferenceObligationTests.Register(test, work);
        CleanupInstrumentationTests.Register(test, work);
        ProjectCompositionTests.RegisterCore(test, work);
        PrimitiveManifestTests.RegisterCore(test, work);
        test("suite fixtures are released after success and failure without removing shared assets", () =>
        {
            string parent = Directory.CreateDirectory(Path.Combine(work, "suite-cleanup")).FullName;
            string shared = Path.Combine(parent, "shared-tool-manifest.json");
            File.WriteAllText(shared, "{}");
            for (int index = 0; index < 2; index++)
            {
                Program.RunSuite(parent, "fixture", directory =>
                {
                    Equal(0, Directory.GetFiles(directory).Length);
                    File.WriteAllBytes(Path.Combine(directory, "archive-input"), new byte[1024]);
                });
                True(!Directory.Exists(Path.Combine(parent, "fixture")));
                Equal(1, Directory.GetFiles(parent, "*", SearchOption.AllDirectories).Length);
            }
            ThrowsAny<InvalidOperationException>(() => Program.RunSuite(parent, "failed", directory =>
            {
                File.WriteAllText(Path.Combine(directory, "partial-output"), "incomplete");
                throw new InvalidOperationException("Synthetic suite failure.");
            }));
            True(!Directory.Exists(Path.Combine(parent, "failed")));
            Equal("{}", File.ReadAllText(shared));
        });
        test("review writers normalize absolute evidence and aliases into relocatable project-relative records", () =>
        {
            string root = Path.Combine(work, "relative-review"), moved = Path.Combine(work, "relative-review-moved");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "input.cs"), "class Input {}");
            File.WriteAllText(Path.Combine(root, "evidence.json"), "{}");
            AnalysisProject project = new(Schema.Version, "analysis-project", "relative-review", new(),
                new("net10.0", "14", "enable", false, true, []), "requirements.json", [],
                [new("scope", "Synthetic scope review.", [], ["input.cs"])], "reviews");
            string projectPath = Path.Combine(root, "project.json");
            File.WriteAllText(projectPath, System.Text.Json.JsonSerializer.Serialize(project, Files.Json));
            ProjectAcceptance.RecordReview(projectPath, project, new(Schema.Version, "acceptance-policy", project.Id, []), new(["project", "review", "--obligation", "scope",
                "--reviewer", "test-only", "--rationale", "Synthetic relocation control.",
                "--evidence", Path.Combine(root, "evidence.json"), "--evidence", @".\evidence.json",
                "--evidence", Path.Combine(root, "input.cs")]));
            string decision = Directory.GetFiles(Path.Combine(root, "reviews", "scope")).Single();
            ReviewDecision review = ProjectInputs.Read<ReviewDecision>(decision);
            Equal(2, review.Evidence.Count);
            Equal(2, review.Fingerprints.Count);
            True(review.Evidence.Concat(review.Fingerprints.Keys).All(p => !FilePaths.IsAbsolute(p)));
            Equal("accepted", ProjectAcceptance.ReviewStatus(projectPath, project, "scope"));
            Directory.Move(root, moved);
            Equal("accepted", ProjectAcceptance.ReviewStatus(Path.Combine(moved, "project.json"), project, "scope"));
            File.AppendAllText(Path.Combine(moved, "input.cs"), " ");
            Equal("stale", ProjectAcceptance.ReviewStatus(Path.Combine(moved, "project.json"), project, "scope"));
        });
        // Scenario: a review recorded on a CRLF checkout is written with normalized_line_hashing true and stays accepted
        // when the same inputs and evidence are checked out with LF. A binary-extension input is still hashed raw, and
        // a content change still makes the review stale.
        test("recorded reviews use normalized line hashing for text inputs and raw hashing for binaries", () =>
        {
            string root = Directory.CreateDirectory(Path.Combine(work, "review-line-endings")).FullName;
            string input = Path.Combine(root, "input.cs"), library = Path.Combine(root, "library.dll"), evidence = Path.Combine(root, "evidence.md");
            File.WriteAllText(input, "class Input\r\n{\r\n}\r\n");
            File.WriteAllText(library, "MZ\r\n");
            File.WriteAllText(evidence, "Reviewed\r\nfindings\r\n");
            AnalysisProject project = new(Schema.Version, "analysis-project", "review-line-endings", new(),
                new("net10.0", "14", "enable", false, true, []), "requirements.json", [],
                [new("scope", "Synthetic scope review.", [], ["input.cs", "library.dll"])], "reviews");
            string projectPath = Path.Combine(root, "project.json");
            File.WriteAllText(projectPath, System.Text.Json.JsonSerializer.Serialize(project, Files.Json));
            ProjectAcceptance.RecordReview(projectPath, project, new(Schema.Version, "acceptance-policy", project.Id, []), new(["project", "review",
                "--obligation", "scope", "--reviewer", "test-only", "--rationale", "Synthetic line-ending control.", "--evidence", "evidence.md"]));
            string decision = Directory.GetFiles(Path.Combine(root, "reviews", "scope")).Single();
            using (var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(decision)))
                True(document.RootElement.GetProperty("normalized_line_hashing").GetBoolean());
            ReviewDecision review = ProjectInputs.Read<ReviewDecision>(decision);
            Equal(Files.HashTextFile(input, true), review.Fingerprints["input.cs"]);
            True(review.Fingerprints["input.cs"] != Files.Hash(input));
            Equal(Files.Hash(library), review.Fingerprints["library.dll"]);
            File.WriteAllText(input, "class Input\n{\n}\n");
            File.WriteAllText(evidence, "Reviewed\nfindings\n");
            Equal("accepted", ProjectAcceptance.ReviewStatus(projectPath, project, "scope"));
            File.WriteAllText(library, "MZ\n");
            Equal("stale", ProjectAcceptance.ReviewStatus(projectPath, project, "scope"));
            File.WriteAllText(library, "MZ\r\n");
            Equal("accepted", ProjectAcceptance.ReviewStatus(projectPath, project, "scope"));
            File.WriteAllText(evidence, "Reviewed\nother findings\n");
            Equal("stale", ProjectAcceptance.ReviewStatus(projectPath, project, "scope"));
        });
        // Scenario: a review decision without normalized_line_hashing keeps raw fingerprints, so it does not write the
        // property and a line-ending-only change makes it stale; hashes written by earlier versions stay valid.
        test("review decisions without normalized_line_hashing compare raw bytes", () =>
        {
            string root = Path.Combine(work, "review-raw");
            Directory.CreateDirectory(Path.Combine(root, "reviews", "scope"));
            string input = Path.Combine(root, "input.cs");
            string evidence = Path.Combine(root, "evidence.md");
            File.WriteAllText(input, "class Input\r\n{\r\n}\r\n");
            File.WriteAllText(evidence, "Reviewed\r\n");
            ReviewObligation obligation = new("scope", "Synthetic review.", [], ["input.cs"]);
            AnalysisProject project = new(Schema.Version, "analysis-project", "review-raw", new(),
                new("net10.0", "14", "enable", false, true, []), "requirements.json", [], [obligation], "reviews");
            ReviewDecision review = new(Schema.Version, "review-decision", "scope", Schema.Hash(obligation),
                "accepted", "test-only", "Synthetic raw control.", DateTimeOffset.UtcNow,
                new() { ["input.cs"] = Files.Hash(input), ["evidence.md"] = Files.Hash(evidence) }, ["evidence.md"]);
            string json = System.Text.Json.JsonSerializer.Serialize(review, Files.Json);
            True(!json.Contains("normalized_line_hashing", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(root, "reviews", "scope", "decision.json"), json);
            Equal("accepted", ProjectAcceptance.ReviewStatus(Path.Combine(root, "project.json"), project, "scope"));
            File.WriteAllText(input, "class Input\n{\n}\n");
            Equal("stale", ProjectAcceptance.ReviewStatus(Path.Combine(root, "project.json"), project, "scope"));
        });
        test("review readers preserve absolute recorded identities and reject ambiguous fingerprint aliases", () =>
        {
            string root = Path.Combine(work, "review-identity");
            Directory.CreateDirectory(Path.Combine(root, "reviews", "scope"));
            string input = Path.Combine(root, "input.cs");
            File.WriteAllText(input, "class Input {}");
            ReviewObligation obligation = new("scope", "Synthetic review.", [], ["input.cs"]);
            AnalysisProject project = new(Schema.Version, "analysis-project", "review-identity", new(),
                new("net10.0", "14", "enable", false, true, []), "requirements.json", [], [obligation], "reviews");
            string decision = Path.Combine(root, "reviews", "scope", "decision.json");
            ReviewDecision review = new(Schema.Version, "review-decision", "scope", Schema.Hash(obligation),
                "accepted", "test-only", "Synthetic original-path control.", DateTimeOffset.UtcNow,
                new() { [input] = Files.Hash(input) }, [input]);
            File.WriteAllText(decision, System.Text.Json.JsonSerializer.Serialize(review, Files.Json));
            Equal("accepted", ProjectAcceptance.ReviewStatus(Path.Combine(root, "project.json"), project, "scope"));
            review.Fingerprints.Add("input.cs", Files.Hash(input));
            File.WriteAllText(decision, System.Text.Json.JsonSerializer.Serialize(review, Files.Json));
            ThrowsAny<InputException>(() => ProjectAcceptance.ReviewStatus(Path.Combine(root, "project.json"), project, "scope"));
            if (OperatingSystem.IsWindows())
                ThrowsAny<InputException>(() => FilePaths.Relative(@"Z:\outside.txt", @"C:\project"));
        });
        test("summary output retains outcomes coverage diagnostics and receipt locations without provenance bulk", () =>
        {
            WorkflowRun receipt = new() {
                Project = "pilot", ProjectDirectory = work, Scenario = "synthetic",
                ProjectSha256 = new('0', 64), RequirementsSha256 = new('0', 64),
                ExecutionStatus = "incomplete",
                Fingerprints = new Dictionary<string, string> { ["large"] = new('x', 10000) },
                Stages = [new("native", "tlc", "incomplete", "incomplete", @"native\result.json", "", ["TLC1000"], 0)],
                Diagnostics = [new(ErrorCode.WorkflowStageFailed, "precise native failure")]
            };
            string full = System.Text.Json.JsonSerializer.Serialize(receipt, Files.Json);
            string summary = CommandSummary.Create(receipt, new(["project", "run", "--format", "summary", "--output", work])).ToJsonString(Files.Json);
            True(summary.Length < full.Length / 4);
            using var result = System.Text.Json.JsonDocument.Parse(summary);
            var root = result.RootElement;
            Equal("command-summary", root.GetProperty("kind").GetString());
            Equal("analysis-run", root.GetProperty("result_kind").GetString());
            Equal("incomplete", root.GetProperty("execution_status").GetString());
            Equal("incomplete", root.GetProperty("stages")[0].GetProperty("outcome").GetString());
            Equal(@"native\result.json", root.GetProperty("stages")[0].GetProperty("evidence").GetString());
            True(root.GetProperty("presentation_only").GetBoolean());
            True(!root.TryGetProperty("fingerprints", out _));
            Equal(FilePaths.Full(work), root.GetProperty("output").GetString());
            True(summary.Contains("precise native failure", StringComparison.Ordinal));
            True(full.Contains("fingerprints", StringComparison.Ordinal));
        });
        test("summary CLI errors retain nonzero exit and diagnostics instead of a success-shaped projection", () =>
        {
            var result = TestCli.Run(["project", "check", "--project", Path.Combine(work, "missing-project.json"), "--format", "summary"]);
            Equal(2, result.Code);
            using var document = System.Text.Json.JsonDocument.Parse(result.Json);
            Equal("command-error", document.RootElement.GetProperty("result_kind").GetString());
            Equal("incomplete", document.RootElement.GetProperty("status").GetString());
            True(document.RootElement.GetProperty("diagnostics").GetArrayLength() > 0);
        });
        // Scenario: the same authored text checked out with LF, CRLF or lone CR line breaks has one normalized hash,
        // while raw hashes distinguish the bytes. `project hash` reports the normalized hash by default and the raw
        // hash on request.
        test("normalized text hashes treat crlf and lone cr as lf while raw hashes are preserved", () =>
        {
            string directory = Directory.CreateDirectory(Path.Combine(work, "text-pins")).FullName;
            string lf = Path.Combine(directory, "lf.cfg"), crlf = Path.Combine(directory, "crlf.cfg");
            File.WriteAllText(lf, "SPECIFICATION Spec\nINVARIANT Safety\n");
            File.WriteAllText(crlf, "SPECIFICATION Spec\r\nINVARIANT Safety\r\n");
            True(Files.Hash(lf) != Files.Hash(crlf));
            Equal(Files.Hash(crlf), Files.HashTextFile(crlf, false));
            Equal(Files.HashTextFile(lf, true), Files.HashTextFile(crlf, true));
            Equal(Files.Hash(lf), Files.HashTextFile(crlf, true));
            Equal(Files.HashTextBytes("a\nb\n"u8), Files.HashTextBytes("a\r\nb\r"u8));
            Equal(Files.HashTextBytes("a\nb"u8), Files.HashTextBytes("a\rb"u8));
            Equal(Files.HashTextBytes("a\n\nb"u8), Files.HashTextBytes("a\r\r\nb"u8));
            True(Files.HashTextBytes("a\r\r\nb"u8) != Files.HashTextBytes("a\nb"u8));
            foreach (var (mode, expected) in new (string? Mode, string Expected)[] { (null, Files.Hash(lf)), ("true", Files.Hash(lf)), ("false", Files.Hash(crlf)) })
            {
                var result = TestCli.Run(mode == null ? ["project", "hash", "--file", crlf] : ["project", "hash", "--file", crlf, "--normalized-line-hashing", mode]);
                Equal(0, result.Code);
                using var document = System.Text.Json.JsonDocument.Parse(result.Json);
                Equal("text-pin", document.RootElement.GetProperty("kind").GetString());
                Equal(FilePaths.Full(crlf), document.RootElement.GetProperty("path").GetString());
                Equal(mode != "false", document.RootElement.GetProperty("normalized_line_hashing").GetBoolean());
                Equal(expected, document.RootElement.GetProperty("sha256").GetString());
            }
            Equal(2, TestCli.Run(["project", "hash", "--file", crlf, "--normalized-line-hashing", "yes"]).Code);
            Equal(2, TestCli.Run(["project", "hash", "--file", Path.Combine(directory, "missing.cfg")]).Code);
            Equal(2, TestCli.Run(["project", "hash"]).Code);
        });
        // Scenario: streaming the text hash in small chunks splits CR LF pairs and lone CRs across chunk boundaries,
        // and must still equal SHA-256 of the content with each CR LF pair and each remaining lone CR replaced by LF.
        test("streamed normalized text hashes handle line breaks split across read chunks", () =>
        {
            foreach (string text in new[] { "", "\r", "\n", "\r\n", "\r\r\n", "\n\n", "a\r", "a\rb", "a\nb", "a\r\nb\r\n", "\r\r\r\n\n\r", "ab\r\ncd\re\r", "\r\n\n\r\r\n", "\n\r", "\r\r" })
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
                    text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')))).ToLowerInvariant();
                Equal(expected, Files.HashTextBytes(bytes));
                for (int chunkSize = 1; chunkSize <= 4; chunkSize++)
                {
                    using MemoryStream stream = new(bytes);
                    Equal(expected, Files.HashTextStream(stream, chunkSize));
                }
            }
        });
        // Scenario: an acceptance policy written by TlaLink places normalized_line_hashing with the document header,
        // before requirements, so the hashing mode precedes the pins it governs.
        test("written acceptance policies place normalized_line_hashing before requirements", () =>
        {
            string json = System.Text.Json.JsonSerializer.Serialize(
                new AcceptancePolicy(Schema.Version, "acceptance-policy", "p", [], true), ProjectInputs.Json);
            using var document = System.Text.Json.JsonDocument.Parse(json);
            Equal("schema_version,kind,project,normalized_line_hashing,requirements",
                string.Join(",", document.RootElement.EnumerateObject().Select(property => property.Name)));
        });
        test("legacy top-level workflow verbs are rejected by the public CLI", () =>
        {
            TextWriter previous = Console.Out;
            using StringWriter output = new();
            try
            {
                Console.SetOut(output);
                Equal(2, TlaLink.Program.Main(["doctor", "--project", "legacy.json"]));
            }
            finally { Console.SetOut(previous); }
            True(output.ToString().Contains("task namespace", StringComparison.Ordinal));
        });
        test("acceptance summary preserves current review status separately from recorded disposition", () =>
        {
            AcceptanceResult packet = AcceptanceSummaryTests.Packet(reviews: [
                new("source-contract", "stale", new(Schema.Version, "review-decision", "source-contract",
                    new('0', 64), "accepted", "test-only", "old assertion", DateTimeOffset.UtcNow,
                    new Dictionary<string, string> { ["large"] = new('x', 10000) }, []),
                    "Synthetic source contract.", null)
            ]);
            var summary = System.Text.Json.Nodes.JsonNode.Parse(
                CommandSummary.Create(packet, new(["project", "accept", "--format", "summary"])).ToJsonString())!.AsObject();
            Equal("stale", summary["review_status"]![0]!["status"]!.GetValue<string>());
            Equal("accepted", summary["review_status"]![0]!["disposition"]!.GetValue<string>());
            Equal("test-only", summary["review_status"]![0]!["reviewer"]!.GetValue<string>());
            True(!summary.ToJsonString().Contains("fingerprints", StringComparison.Ordinal));
        });
        test("streamed fingerprints preserve exact bytes without whole-file allocations", () =>
        {
            string path = Path.Combine(work, "streamed-hash.bin");
            byte[] bytes = new byte[1024 * 1024];
            new Random(42).NextBytes(bytes);
            File.WriteAllBytes(path, bytes);
            string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            _ = Files.Hash(path);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Equal(expected, Files.Hash(path));
            True(GC.GetAllocatedBytesForCurrentThread() - allocated < bytes.Length / 4);
            File.WriteAllBytes(path, []);
            Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", Files.Hash(path));
        });
        test("path inputs normalize either separator and remove dot segments and trailing separators", () =>
        {
            Equal(Path.Combine(work, "target"), FilePaths.Full(@"child\..\target\", work));
            Equal(Path.Combine(work, "target"), FilePaths.Full("child/../target/", work));
        });
        test("file identity follows host case sensitivity without rewriting spelling", () =>
        {
            Equal(OperatingSystem.IsWindows(), FilePaths.Comparer.Equals("Case.cs", "case.cs"));
            Equal(Path.Combine(work, "Case.cs"), FilePaths.Full("Case.cs", work));
            string upper = Path.Combine(work, "Case.cs"), lower = Path.Combine(work, "case.cs");
            File.WriteAllText(upper, "class Upper {}");
            File.WriteAllText(lower, "class Lower {}");
            Equal(OperatingSystem.IsWindows() ? 1 : 2, Files.Discover([upper, lower], ".cs").Count);
        });
        test("foreign absolute evidence paths remain identifiable without local reinterpretation", () =>
        {
            True(FilePaths.IsAbsolute(@"C:\evidence\input.cs"));
            True(FilePaths.IsAbsolute(@"\\server\share\input.cs"));
            True(FilePaths.IsAbsolute("/evidence/input.cs"));
            Equal(OperatingSystem.IsWindows(), FilePaths.IsNativeAbsolute(@"C:\evidence\input.cs"));
            Equal(OperatingSystem.IsWindows(), FilePaths.IsNativeAbsolute(@"\\server\share\input.cs"));
            Equal(!OperatingSystem.IsWindows(), FilePaths.IsNativeAbsolute("/evidence/input.cs"));
            if (!OperatingSystem.IsWindows())
            {
                Throws(() => FilePaths.Full(@"C:\evidence\input.cs"));
                Throws(() => FilePaths.Full(@"\\server\share\input.cs"));
            }
        });
        foreach (string text in new[] {
            "@tla 1 model A;", "@tla 2 model A;", "@tla 3 model A;", "@link 2 model A;", "@link model A",
            "@link state A typo=B;", "@link step A point=commit point=complete;",
            "@link step A point=done;", "@link step A classification=maybe;",
            "@link state A type=object;", "@link step A hook=inside;",
            "@link state A guard=\"\";", "@link state A guard=\"\\q\";",
            "@link;", "@link nonsense A;", "@link state \"not an ID\";"
        }) test("grammar rejects " + text, () => Throws(() => Markup.Parse(text, 0, text.Length)));
        test("typed JSON contains several annotation entries", () => Equal(3, Markup.Parse("""
            @link {"bind":[{"id":"M::Active"},{"id":"M::Admit"}],
            "capture":[{"binding":"M::Active","guard":"this.gate","type":"int","units":"frames"}]}
            """, 0, 1).Count));
        test("comment-looking nonannotation ignored", () => Equal(0, Markup.Parse("hello @link model A;", 0, 1).Count));
        test("annotation commands require explicit supported context", () =>
        {
            foreach (string command in CliOptions.AnnotationCommands)
            {
                string[] prefix = command switch {
                    "links" => ["links", "check"],
                    "inspect-source" => ["source", "inspect"],
                    "inspect" => ["tla", "inspect"],
                    "check" => ["tla", "check"],
                    "review" => ["tla", "review"],
                    "instrument" => ["tla", "instrument"],
                    "validate-trace" => ["tla", "validate-trace"],
                    "inspect-integrated" => ["integrated", "inspect"],
                    "verify-integrated" => ["integrated", "verify"],
                    "test-integrated" => ["integrated", "test"],
                    "check-veil" => ["veil", "check"],
                    "instrument-veil" => ["veil", "instrument"],
                    "validate-veil-trace" => ["veil", "validate-trace"],
                    _ => throw new InvalidOperationException(command)
                };
                var missing = TestCli.Run(prefix);
                Equal(2, missing.Code);
                True(missing.Json.Contains("TL001", StringComparison.Ordinal));
                var unsupported = TestCli.Run([.. prefix, "--annotation-version", "2"]);
                Equal(2, unsupported.Code);
                True(unsupported.Json.Contains("TL001", StringComparison.Ordinal));
            }
            Markup.RequireVersion(4);
            Equal(0, Markup.Parse("@linkage is unrelated", 0, 1).Count);
        });
        test("TLA nested comments and strings", () => Equal(2, Markup.TlaComments("\"(* not a comment *)\"\n(* outer (* nested *) *)\n\\* line").Count));
        test("TLA unterminated comment", () => Throws(() => Markup.TlaComments("(* broken")));
        test("UTF16LE original byte hash", () =>
        {
            string path = Path.Combine(work, "utf16le.cs");
            File.WriteAllText(path, "class A { }\r\n", Encoding.Unicode);
            Dictionary<string, string> pins = [];
            Equal("class A { }\r\n", Files.ReadPinned(path, pins));
            Equal(Files.Hash(path), pins[path]);
        });
        test("UTF16BE", () =>
        {
            string path = Path.Combine(work, "utf16be.cs");
            File.WriteAllText(path, "class A { }", Encoding.BigEndianUnicode);
            Equal("class A { }", Files.Read(path));
        });
        test("invalid UTF8 explicit failure", () =>
        {
            string path = Path.Combine(work, "invalid.cs"); File.WriteAllBytes(path, [0xff, 0xff, 0xff]);
            ThrowsAny<DecoderFallbackException>(() => Files.Read(path));
        });
        test("fingerprint merge rejects conflict", () =>
        {
            Dictionary<string, string> pins = []; Files.Pin(pins, "same", "first");
            Throws(() => Files.Pin(pins, "same", "different"));
        });
        test("new-file writes never overwrite", () =>
        {
            string path = Path.Combine(work, "exclusive.json");
            Files.WriteNew(path, new { good = true });
            ThrowsAny<IOException>(() => Files.WriteNew(path, new { good = false }));
        });
        test("new-file writes create missing output directories", () =>
        {
            string path = Path.Combine(work, "receipts", "nested", "receipt.json");
            Files.WriteNew(path, new { good = true });
            True(File.Exists(path));
        });
        test("missing explicit scope fails", () => Throws(() => Files.Discover([Path.Combine(work, "absent")], ".cs")));
        test("wrong extension fails", () => Throws(() => Files.Discover([Path.Combine(work, "exclusive.json")], ".cs")));

        string source = """

            class C {
              readonly object gate = new();
              /* @link {"bind":[{"id":"M::Active"}],"capture":[{"binding":"M::Active","guard":"gate","type":"int"}]} */
              int active;
              void Admit() { lock (gate) {
                /* @link {"bind":[{"id":"M::Admit"}],"capture":[{"binding":"M::Admit","actor":"1","operation":"1","point":"commit","classification":"transition","observe":["M::Active"]}]} */
                active++;
              }}
            }
            """;
        (CSharpScope, List<ModelBinding>, Packet) Scope(string text, string name)
        {
            string path = Path.Combine(work, name + ".cs"); File.WriteAllText(path, text);
            CSharpScope scope = CSharpScope.Parse([path]);
            List<ModelBinding> model = scope.Bindings.Select(b => new ModelBinding(b.Model, b.Tag,
                new(b.Tag.Identity, "", b.Tag.Kind, new("synthetic.tla", 1, 1), ""), 0)).ToList();
            return (scope, model, Review.Build("check", scope, model, [], []));
        }
        test("Roslyn resolved scalar state and lock", () =>
        {
            var (scope, _, packet) = Scope(source, "resolved");
            Equal("passed", packet.LinksStatus); Equal(2, packet.Links.Count);
            Equal("gate", packet.Links.Single(l => l.Kind == "step").Locks.Single());
            InstrumentManifest manifest = Instrumentation.Generate(scope, ScopeModels(scope), packet, Path.Combine(work, "instrumented"));
            Equal(1, manifest.Events.Count); Equal("int", manifest.Events[0].Observations.Single().Type);
        });
        test("unrelated same-named field is not mapped", () =>
        {
            var (_, _, packet) = Scope(source + "\nclass Other { int active; void F() { active++; } }", "unrelated");
            Equal("passed", packet.LinksStatus);
            Equal(1, packet.Links.Single(l => l.Kind == "state").CandidateAccesses.Count);
        });
        test("same-line write outside linked span is detected", () =>
        {
            var (_, _, packet) = Scope(source.Replace("active++;", "active++; active++;"), "adjacent");
            True(packet.Diagnostics.Any(d => d.Code == "TL200"));
        });
        test("deconstruction writes detected", () =>
        {
            var (_, _, packet) = Scope(source.Replace("active++;", "active++; (active, active) = (1, 2);"), "deconstruct");
            True(packet.Diagnostics.Any(d => d.Code == "TL200"));
        });
        test("ref escape detected", () =>
        {
            var (_, _, packet) = Scope(source.Replace("active++;", "active++; ref int escaped = ref active;"), "refescape");
            True(packet.Diagnostics.Any(d => d.Code == "TL200"));
        });
        test("unresolved compilation is incomplete, never instrumentation success", () =>
        {
            var (scope, models, packet) = Scope(source.Replace("active++;", "Missing.Call();"), "unresolved");
            Equal("incomplete", packet.LinksStatus);
            Throws(() => Instrumentation.Generate(scope, models, packet, Path.Combine(work, "unresolved-out")));
        });
        test("CSharp syntax errors are structural failures", () =>
        {
            var (_, _, packet) = Scope(source.Replace("active++;", "active++; ???;"), "syntax");
            Equal("failed", packet.LinksStatus); True(packet.Diagnostics.Any(d => d.Code == "TL010"));
        });
        test("model namespace uses nearest annotated type", () =>
        {
            string text = source.Replace("void Admit()", " class Nested { /* @link {\"bind\":[{\"id\":\"Inner::Count\"}]} */ int count; }\nvoid Admit()");
            var (scope, _, _) = Scope(text, "nested");
            Equal("Inner", scope.Bindings.Single(b => b.BindingId == "Inner::Count").Model);
        });
        test("duplicate binding identities cannot retarget the same source point", () =>
        {
            var (_, _, packet) = Scope(source.Replace("\"id\":\"M::Active\"",
                "\"id\":\"M::Active\"},{\"id\":\"M::Active\""), "ambiguous-namespace");
            Equal("failed", packet.LinksStatus); True(packet.Diagnostics.Any(d => d.Code == "TL102"));
        });
        test("string cannot create CSharp annotations", () =>
        {
            var (scope, _, _) = Scope(source.Replace("int active;", "int active; string ignored = \"/* @link step Fake; */\";"), "string");
            True(scope.Bindings.All(b => b.Tag.Identity != "Fake"));
        });
        test("unsupported CSharp annotation version rejected explicitly", () =>
        {
            var (_, _, packet) = Scope(source.Replace("@link", "@tla 1"), "unsupported-version");
            Equal("failed", packet.LinksStatus); True(packet.Diagnostics.Any(d => d.Message.Contains("Replace @tla")));
        });
        test("conditional compilation uses supplied symbols", () =>
        {
            string path = Path.Combine(work, "conditional.cs");
            File.WriteAllText(path, "#if PILOT\n" + source + "\n#endif");
            Equal(0, CSharpScope.Parse([path], defines: []).Bindings.Count);
            Equal(2, CSharpScope.Parse([path], defines: ["PILOT"]).Bindings.Count);
        });
        test("selection requires one linked step", () =>
        {
            var (scope, models, _) = Scope(source, "selection");
            Equal(1, Review.Build("review", scope, models, [], [], "M::Admit").Links.Count);
            Throws(() => Review.Build("review", scope, models, [], [], "Missing"));
        });
        test("duplicate model stable IDs rejected", () =>
        {
            var (scope, models, _) = Scope(source, "duplicates");
            models.Add(models[0]);
            True(Review.Build("check", scope, models, [], []).Diagnostics.Any(d => d.Code == "TL102"));
        });
        foreach ((string name, string candidate) in new[] {
            ("wrong guard", source.Replace("\"guard\":\"gate\"", "\"guard\":\"missing\"")),
            ("mutable guard", source.Replace("readonly object gate", "object gate")),
            ("wrong observation type", source.Replace("\"type\":\"int\"", "\"type\":\"bool\"")),
            ("unresolved classification", source.Replace("\"classification\":\"transition\"", "\"classification\":\"unresolved\"")),
            ("unknown observation", source.Replace("\"observe\":[\"M::Active\"]", "\"observe\":[\"M::Unknown\"]")),
            ("missing actor", source.Replace("\"actor\":\"1\",", "")),
            ("missing operation", source.Replace("\"operation\":\"1\",", "")),
            ("getter identity", source.Replace("class C {", "class C { int Identity => 1;").Replace("\"actor\":\"1\"", "\"actor\":\"Identity\"")),
            ("getter receiver chain", source.Replace("class C {", "class C { C Owner => this; readonly int identity = 1;").Replace("\"actor\":\"1\"", "\"actor\":\"Owner.identity\"")),
            ("another receiver lock", source.Replace("void Admit()", "void Admit(C other)").Replace("lock (gate)", "lock (other.gate)")),
            ("getter guard chain", source.Replace("class C {", "class C { C Owner => this;").Replace("\"guard\":\"gate\"", "\"guard\":\"Owner.gate\"").Replace("lock (gate)", "lock (Owner.gate)")),
            ("prefix increment identity", source.Replace("\"actor\":\"1\"", "\"actor\":\"++active\"")),
            ("call identity", source.Replace("\"actor\":\"1\"", "\"actor\":\"GetHashCode()\"")),
            ("hook inside lock", source.Replace("\"point\":\"commit\"", "\"hook\":\"before\",\"point\":\"commit\"")),
            ("fault capture", source.Replace("\"point\":\"commit\"", "\"point\":\"fault\"")),
            ("duplicate observation", source.Replace("\"observe\":[\"M::Active\"]", "\"observe\":[\"M::Active\",\"M::Active\"]"))
        }) test("instrumentation rejects " + name, () =>
        {
            var (scope, models, packet) = Scope(candidate, "reject-" + name.Replace(' ', '-'));
            Throws(() => Instrumentation.Generate(scope, models, packet, Path.Combine(work, "out-" + name.Replace(' ', '-'))));
        });
        test("comments cannot jump over declarations", () =>
        {
            var (_, _, packet) = Scope(source.Replace("int active;", "void Intervening() {} int active;"), "attachment");
            True(packet.Diagnostics.Any(d => d.Code == "TL003"));
        });
        test("calls callbacks await and finally remain explicit review boundaries", () =>
        {
            string text = """

                class C {
                  System.Threading.Tasks.Task Work() => System.Threading.Tasks.Task.CompletedTask;
                  void Run(System.Action action) => action();
                  void Cleanup() {}
                  async System.Threading.Tasks.Task F() {
                    /* @link {"bind":[{"id":"M::Block"}]} */
                    { try { Run(() => Cleanup()); await Work(); } finally { Cleanup(); } }
                  }
                }
                """;
            var (_, _, packet) = Scope(text, "boundaries");
            var kinds = packet.Links.Single().Boundaries.Select(b => b.Kind).ToHashSet();
            True(kinds.Contains("InvocationExpression") && kinds.Any(k => k.EndsWith("LambdaExpression", StringComparison.Ordinal)) &&
                kinds.Contains("AwaitExpression") && kinds.Contains("FinallyClause"));
            Equal("not-run", packet.ConformanceStatus);
        });
        test("Unicode prefixes and intervening ordinary comments preserve UTF16 source spans", () =>
        {
            string text = " class C { void F() { string x = \"\\u03bb\"; /* @link {\"bind\":[{\"id\":\"M::X\"}]} */ // comment\n x = \"a\"; } }";
            text = text.Replace("\\u03bb", "\u03bb", StringComparison.Ordinal);
            var (scope, _, _) = Scope(text, "unicode");
            Equal("x = \"a\";", scope.Bindings.Single().Endpoint.Source);
            Equal(2, scope.Bindings.Single().Endpoint.Location.Line);
        });
        test("duplicate CSharp stable IDs fail structural review", () =>
        {
            var (_, _, packet) = Scope(source.Replace("active++;", "active++; /* @link {\"bind\":[{\"id\":\"M::Admit\"}]} */ active--;"), "duplicate-source");
            True(packet.Diagnostics.Any(d => d.Code == "TL102"));
            Equal("failed", packet.LinksStatus);
        });
    }

    private static List<ModelBinding> ScopeModels(CSharpScope scope) => scope.Bindings.Select(b => new ModelBinding(b.Model, b.Tag,
        new(b.Tag.Identity, "", b.Tag.Kind, new("synthetic.tla", 1, 1), ""), 0)).ToList();
    public static void True(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed."); }
    public static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, got {actual}."); }
    public static void Throws(Action action) => ThrowsAny<InputException>(action);
    public static void ThrowsAny<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
}
