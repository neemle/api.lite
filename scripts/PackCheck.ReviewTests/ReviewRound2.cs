using System.IO.Compression;
using System.Xml.Linq;
using PackCheck;

// Provenance: item APIL-60, pass FULL, round 2, exchange Q1 (PackCheck delta). Proposed tests, placed as proposed
// (layout and wiring only).
internal static partial class ReviewTests
{
    private static (string Name, Action Run)[] Round2Rows() =>
    [
        ("review2-dispatch-result-replaced", DispatchResultReplaced),
        ("review2-composer-decoy-id", ComposerDecoyId),
        ("review2-composer-decoy-version", ComposerDecoyVersion),
        ("review2-composer-decoy-license", ComposerDecoyLicense),
        ("review2-json-decoy-repository-commit", JsonDecoyRepositoryCommit),
        ("review2-record-reason-boundary", RecordReasonBoundary),
        ("review2-record-diagnostic-path-isolation", RecordDiagnosticPathIsolation),
        ("review2-independent-fault-identities", IndependentFaultIdentities),
    ];

    static void DispatchResultReplaced()
    {
        var sample = Sample();

        var changed = ReplaceOnce(
            sample,
            MaterializedToolDispatchPlants.DispatchEnd,
            "    _ => null\n"
            + "} is null ? null : "
            + "global::System.Threading.Tasks.Task"
            + ".FromResult(\"wrong\");\n");

        var faults = MaterializedToolCheck.Faults(changed);

        Assert(
            faults.Count == 1
            && faults[0].StartsWith(
                MaterializedToolCheck.DispatchMismatch,
                StringComparison.Ordinal),
            "The dispatch replaced the wrapper's result "
            + "after the switch expression: "
            + string.Join(" | ", faults));
    }

    static byte[] RewriteNuspec(
        byte[] original,
        Action<XElement> rewrite)
    {
        using var memory = new MemoryStream();

        memory.Write(original);
        memory.Position = 0;

        using (var zip = new ZipArchive(
            memory,
            ZipArchiveMode.Update,
            leaveOpen: true))
        {
            var entry = zip.Entries.Single(
                e => e.FullName.EndsWith(
                    ".nuspec",
                    StringComparison.Ordinal));

            XDocument document;

            using (var stream = entry.Open())
            {
                document = XDocument.Load(stream);
            }

            rewrite(document.Root!);

            entry.Delete();

            var replacement = zip.CreateEntry(
                "package.nuspec");

            using var output = replacement.Open();

            document.Save(output);
        }

        return memory.ToArray();
    }

    static void HideMetadataValue(
        XElement root,
        string field,
        string wrongValue)
    {
        var ns = root.Name.Namespace;
        var metadata = root.Element(ns + "metadata")!;
        var actual = metadata.Element(ns + field)!;

        root.AddFirst(
            new XElement(
                ns + "decoy",
                new XElement(actual)));

        actual.Value = wrongValue;
    }

    static void ComposerDecoyId()
    {
        using var f = new Fixture();

        var original = Package(
            ComposerId,
            ComposerVersion);

        f.WriteComposer(original);
        Clean(f.CheckComposer(), "BASELINE Composer");

        var changed = RewriteNuspec(
            original,
            root => HideMetadataValue(
                root,
                "id",
                "Other.Package"));

        f.WriteComposer(changed);

        var errors = f.CheckComposer();

        Assert(
            errors.Any(e => e.Contains(
                "nuspec says id Other.Package",
                StringComparison.Ordinal)),
            "Composer accepted a decoy ID instead "
            + "of its metadata ID: "
            + string.Join(" | ", errors));
    }

    static void ComposerDecoyVersion()
    {
        using var f = new Fixture();

        var original = Package(
            ComposerId,
            ComposerVersion);

        f.WriteComposer(original);
        Clean(f.CheckComposer(), "BASELINE Composer");

        var changed = RewriteNuspec(
            original,
            root => HideMetadataValue(
                root,
                "version",
                "9.9.9"));

        f.WriteComposer(changed);

        var errors = f.CheckComposer();

        Assert(
            errors.Any(e => e.Contains(
                "nuspec says version 9.9.9",
                StringComparison.Ordinal)),
            "Composer accepted a decoy version "
            + "instead of its metadata version: "
            + string.Join(" | ", errors));
    }

    static void ComposerDecoyLicense()
    {
        using var f = new Fixture();

        var original = Package(
            ComposerId,
            ComposerVersion);

        f.WriteComposer(original);
        Clean(f.CheckComposer(), "BASELINE Composer");

        var changed = RewriteNuspec(
            original,
            root => HideMetadataValue(
                root,
                "license",
                "Apache-2.0"));

        f.WriteComposer(changed, "MIT");

        var errors = f.CheckComposer();

        Assert(
            errors.Any(e => e.Contains(
                "license",
                StringComparison.OrdinalIgnoreCase)),
            "Composer accepted a decoy MIT license "
            + "instead of the actual Apache-2.0 "
            + "metadata license: "
            + string.Join(" | ", errors));
    }

    static void JsonDecoyRepositoryCommit()
    {
        using var f = new Fixture();

        var original = Package(JsonId, Version);

        f.WriteJson(original);
        Clean(f.CheckJson(), "BASELINE JSON");

        string wrongCommit = new('a', 40);

        var changed = RewriteNuspec(
            original,
            root =>
            {
                var ns = root.Name.Namespace;

                var repository = root
                    .Element(ns + "metadata")!
                    .Element(ns + "repository")!;

                root.AddFirst(
                    new XElement(
                        ns + "decoy",
                        new XElement(repository)));

                repository.SetAttributeValue(
                    "commit",
                    wrongCommit);
            });

        f.WriteJson(changed);

        var errors = f.CheckJson();

        Assert(
            errors.Any(e => e.StartsWith(
                "JSONLITE_SOURCE",
                StringComparison.Ordinal)),
            "JsonLite accepted the repository commit "
            + "from a decoy instead of its metadata: "
            + string.Join(" | ", errors));
    }

    static void RecordReasonBoundary()
    {
        var target = new PlantTarget(
            "TEST",
            "record",
            ["version=1.2.3"],
            ["version"],
            (record, failures) =>
            {
                record.Expect(
                    "version",
                    "1.2.3",
                    "expectedly",
                    failures);
            });

        var errors = new List<string>();

        int count = SourceRecordPlants.SelfTest(
            target,
            errors);

        Assert(
            count == 0 && errors.Count != 0,
            "Self-test accepted a diagnostic whose "
            + "reason merely begins with the expected "
            + "reason: "
            + string.Join(" | ", errors));
    }

    static void RecordDiagnosticPathIsolation()
    {
        const string key = "version";
        const string code = "TEST";

        const string path =
            "/tmp/1.2.4, expected/"
            + "(none), expected/"
            + "1.2.3 and 1.2.3, expected/record";

        var target = new PlantTarget(
            code,
            path,
            ["version=1.2.3"],
            [key],
            (record, failures) =>
            {
                var actual = new List<string>();

                record.Expect(
                    key,
                    Version,
                    "expected",
                    actual);

                if (actual.Count != 0)
                {
                    failures.Add(
                        $"{code} {path} records "
                        + $"{key} unrelated diagnostic");
                }
            });

        var errors = new List<string>();

        int count = SourceRecordPlants.SelfTest(
            target,
            errors);

        Assert(
            count == 0 && errors.Count != 0,
            "Self-test accepted diagnostic phrases "
            + "found exclusively in the record path.");
    }

    static void IndependentFaultIdentities()
    {
        var sample = Sample();

        var wrongDispatch = ReplaceOnce(
            sample,
            Arm,
            Arm.Replace(
                "MaterializedPickTool",
                "Other"));

        var wrongCatalogue = ReplaceOnce(
            sample,
            "McpToolSpec[]",
            "McpToolSpecX[]");

        var both = ReplaceOnce(
            wrongDispatch,
            "McpToolSpec[]",
            "McpToolSpecX[]");

        var dispatchFaults =
            MaterializedToolCheck.Independent(
                wrongDispatch);

        var catalogueFaults =
            MaterializedToolCheck.Independent(
                wrongCatalogue);

        var combinedFaults =
            MaterializedToolCheck.Independent(
                both);

        Assert(
            dispatchFaults is { Count: 1 }
            && dispatchFaults[0]
                == MaterializedToolCheck.NoDispatch,
            "Wrong independent dispatch diagnostic.");

        Assert(
            catalogueFaults is { Count: 1 }
            && catalogueFaults[0]
                == MaterializedToolCheck.NoCatalogue,
            "Wrong independent catalogue diagnostic.");

        Assert(
            combinedFaults is { Count: 2 }
            && combinedFaults
                .OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(
                    new[]
                    {
                        MaterializedToolCheck.NoCatalogue,
                        MaterializedToolCheck.NoDispatch
                    }
                    .OrderBy(
                        x => x,
                        StringComparer.Ordinal)),
            "Combined independent diagnostics "
            + "are missing, incorrect or duplicated: "
            + string.Join(" | ", combinedFaults ?? []));
    }
}
