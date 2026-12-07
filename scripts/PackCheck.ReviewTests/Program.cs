using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Neemle.ApiLite.Tests;
using PackCheck;

// APIL-60 FULL round 1, exchange P2: reviewer test source placed (803.6 step 1), the admitted tests only; formatting
// and line length are the only changes. A failed baseline is reported separately so a lexer/fixture mismatch is not
// mistaken for a reproduced bug. Run: dotnet run --project scripts/PackCheck.ReviewTests [-- <test name>...]
internal static partial class ReviewTests
{
const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
const string Version = "1.2.3";
const string ComposerVersion = "2.3.4";
const string Commit = "0123456789abcdef0123456789abcdef01234567";
const string ComposerId = "Neemle.CSharpComposer";
const string JsonId = "Neemle.JsonLite";
const string Emitter = "analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll";
const string ComposerDll = "lib/netstandard2.0/Neemle.CSharpComposer.dll";
const string Arm = "\"materialized.pick\" => MaterializedPickTool(__sp, __pat, __id, __uid, __a)";

static readonly (string Name, Action Run)[] Tests =
[
("dispatch-selector", DispatchSelector),
("dispatch-method-name", DispatchMethodName),
("dispatch-suffix", DispatchSuffix),
("dispatch-shadowed-arm", DispatchShadowed),
("json-cache-mismatch", JsonCacheMismatch),
("composer-wrong-identity", ComposerWrongIdentity),
("json-wrong-identity", JsonWrongIdentity),
("composer-missing-license", ComposerMissingLicense),
("corrupt-nupkg-diagnostic", CorruptNupkg),
("missing-nuspec-diagnostic", MissingNuspec),
("empty-license-diagnostic", EmptyLicense),
("plants-isolated", PlantsIsolated),
("plants-entry-detail", PlantsEntryDetail),
("record-version-valid-mutation", RecordVersionValidMutation),
("numeric-commit-self-test", NumericCommit),
("template-string-binding", TemplateStringBinding),
("template-type-alias", TemplateTypeAlias),
("codeparts-non-opener", CodePartsNonOpener),
("catalogue-reference", CatalogueReference),
("record-diagnostic-isolation", RecordDiagnosticIsolation),
.. OwnRows(),
];

public static int Main(string[] args)
{
if (args.Length == 1 && args[0] == "--list")
{
foreach (var test in Tests) Console.WriteLine(test.Name);
return 0;
}
var names = args.ToHashSet(StringComparer.Ordinal);
var unknown = names.Except(Tests.Select(t => t.Name), StringComparer.Ordinal).ToArray();
if (unknown.Length != 0)
{
Console.Error.WriteLine("Unknown test(s): " + string.Join(", ", unknown));
return 2;
}
int ran = 0, failed = 0;
foreach (var (name, run) in Tests)
{
if (names.Count != 0 && !names.Contains(name)) continue;
ran++;
try { run(); Console.WriteLine($"PASS {name}"); }
catch (Exception ex)
{
failed++;
Console.Error.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
}
}
Console.WriteLine($"{ran - failed}/{ran} passed; {failed} failed.");
return failed == 0 ? 0 : 1;
}

static void Assert(bool condition, string message)
{
if (!condition) throw new InvalidOperationException(message);
}

static string ReplaceOnce(string source, string old, string replacement)
{
int first = source.IndexOf(old, StringComparison.Ordinal);
Assert(first >= 0 && source.IndexOf(old, first + old.Length, StringComparison.Ordinal) < 0,
"FIXTURE: expected exactly one occurrence of " + old);
return source[..first] + replacement + source[(first + old.Length)..];
}

static string Sample()
{
var method = typeof(MaterializedToolPlants).GetMethod("Sample", PrivateStatic)!;
var text = (string)method.Invoke(null, new object?[] { null })!;
var faults = MaterializedToolCheck.Faults(text);
Assert(faults.Count == 0, "BASELINE rejected: " + string.Join(" | ", faults));
return text;
}

static void Reject(string text, string reason)
{
var faults = MaterializedToolCheck.Faults(text);
Assert(faults.Count != 0, "Verifier accepted: " + reason);
}

static void DispatchSelector() => Reject(ReplaceOnce(Sample(), "=> __name switch", "=> __id switch"),
"dispatch uses the request ID rather than the tool name");

static void DispatchMethodName() => Reject(ReplaceOnce(Sample(), "GeneratedTool(", "UnusedTool("),
"dispatch is in the wrong method");

static void DispatchSuffix() => Reject(ReplaceOnce(Sample(), Arm, Arm + ".ContinueWith(_ => \"wrong\")"),
"continuation replaces the wrapper result");

static void DispatchShadowed() => Reject(ReplaceOnce(Sample(), Arm,
"var _ when __name == \"materialized.pick\" => global::System.Threading.Tasks.Task.FromResult(\"wrong\"),\n" + Arm),
"preceding guarded arm intercepts the expected tool");

static void CatalogueReference()
{
var sample = Sample();
var at = sample.LastIndexOf('}');
var changed = sample.Insert(at, "private const string CatalogueMemberName = nameof(GeneratedCatalogue);\n");
var faults = MaterializedToolCheck.Faults(changed);
Assert(faults.Count == 0,
"Unchanged catalogue was refused because of an additional nameof reference: " + string.Join(" | ", faults));
}

static void TemplateStringBinding()
{
var t = new ExactTemplate("§s_x , §s_x");
Assert(t.Mismatch(GeneratedText.Code("\"same\", \"same\""), 0) is null, "BASELINE rejected");
Assert(t.Mismatch(GeneratedText.Code("\"one\", \"two\""), 0) is not null,
"Same string slot matched two distinct values");
}

static void TemplateTypeAlias()
{
var t = new ExactTemplate("§t_a , §t_b");
Assert(t.Mismatch(GeneratedText.Code("One, Two"), 0) is null, "BASELINE rejected");
Assert(t.Mismatch(GeneratedText.Code("One, One"), 0) is null,
"Different type placeholders are incorrectly forced to be distinct");
}

static void CodePartsNonOpener()
{
var tokens = GeneratedText.Code(",");
Assert(tokens.Count == 1 && tokens[0].Text == ",", "BASELINE: comma was not a single code token");
Assert(CodeParts.Close(tokens, 0) == -1, "Close returned a partner for a comma");
}

static object[] Cases() =>
((Array)typeof(MaterializedToolPlants).GetMethod("Cases", PrivateStatic)!.Invoke(null, null)!)
.Cast<object>().ToArray();
static string? Field(object item, string name) => (string?)item.GetType().GetProperty(name)!.GetValue(item);

static void PlantsIsolated()
{
var item = Cases().Single(c => Field(c, "Name") == "no wrapper at all");
var text = Field(item, "Text")!;
var code = GeneratedText.Code(text);
var faults = MaterializedToolCheck.Faults(text);
Assert(faults.Count == 1 && faults[0] == MaterializedToolCheck.NoWrapper,
"BASELINE: planted case did not yield its advertised first fault");
var independent = new List<string>();
foreach (var name in new[] { "CatalogueFault", "WrapperFault", "ArmFault" })
{
var method = typeof(MaterializedToolCheck).GetMethod(name, PrivateStatic)!;
var args = new object?[] { code, -1 };
if (method.Invoke(null, args) is string fault) independent.Add(fault);
}
Assert(independent.Count == 1, "Plant has multiple independent checker faults: " + string.Join(" | ", independent));
}

static void PlantsEntryDetail()
{
var missing = Cases().Where(c => Field(c, "Fault") == MaterializedToolCheck.EntryMismatch &&
string.IsNullOrEmpty(Field(c, "Detail"))).Select(c => Field(c, "Name")).ToArray();
Assert(missing.Length == 0,
"EntryMismatch plants do not assert first-token diagnostics: " + string.Join("; ", missing));
}

static void RecordVersionValidMutation()
{
// Inspect the actual mutation, not a separately reimplemented version of Other().
var target = new PlantTarget("TEST", "record", ["version=1.2.3"], ["version"], (_, _) => { });
var method = typeof(SourceRecordPlants).GetMethod("Planted", PrivateStatic)!;
var plants = (IEnumerable<(string Name, string[] Lines, string Key, string Phrase)>)
method.Invoke(null, new object[] { target })!;
var plant = plants.Single(x => x.Name == "version different");
var mutated = plant.Lines.Single()["version=".Length..];
// Original pin is a simple numeric version; its equality plant should remain a valid simple numeric version.
Assert(System.Version.TryParse(mutated, out _) && mutated != Version,
"Version equality plant uses an invalid version: " + mutated);
}

static void NumericCommit()
{
string commit = new('1', 40);
var target = new PlantTarget("TEST", "record", ["commit=" + commit], ["commit"],
(record, failures) => record.ExpectCommit(commit, failures));
var errors = new List<string>();
int count = SourceRecordPlants.SelfTest(target, errors);
Assert(count > 0 && errors.Count == 0, "A valid all-numeric commit fails its self-test: " + string.Join(" | ", errors));
}

static void RecordDiagnosticIsolation()
{
const string key = "version";
const string code = "TEST";
const string path = "(none)/1.2.3 and 1.2.3";
var target = new PlantTarget(code, path, ["version=1.2.3"], [key], (record, failures) =>
{
var actual = new List<string>();
record.Expect(key, Version, "expected", actual);
// Deliberately broken diagnostic: same wrong-value explanation for every type of bad record.
if (actual.Count != 0) failures.Add($"{code} {path} records version a.2.3");
});
var errors = new List<string>();
int count = SourceRecordPlants.SelfTest(target, errors);
Assert(count == 0 && errors.Count != 0, "Self-test accepted identical wrong diagnostics for all three mutation types");
}

static void JsonCacheMismatch()
{
using var f = new Fixture();
byte[] original = Package(JsonId, Version);
f.WriteJson(original);
f.WriteCache(JsonId, Version, original);
f.WithCache(() =>
{
Clean(f.CheckJson(), "BASELINE JSON");
// Both are valid ZIPs with a nuspec; differ in the emitter bytes.
f.WriteCache(JsonId, Version, Package(JsonId, Version, payload: "different emitter bytes"));
Assert(f.CheckJson().Any(), "Vendored JsonLite passed while the cache contains a different nupkg");
});
}

static void ComposerWrongIdentity()
{
using var f = new Fixture();
f.WriteComposer(Package(ComposerId, ComposerVersion));
Clean(f.CheckComposer(), "BASELINE Composer");
f.WriteComposer(Package("Other.Package", "9.9.9"));
Assert(f.CheckComposer().Any(), "Composer record accepted a nupkg with another id and version");
}

static void JsonWrongIdentity()
{
using var f = new Fixture();
f.WriteJson(Package(JsonId, Version));
Clean(f.CheckJson(), "BASELINE JSON");
f.WriteJson(Package("Other.Package", "9.9.9"));
Assert(f.CheckJson().Any(), "JsonLite record accepted a nupkg with another id and version");
}

static void ComposerMissingLicense()
{
using var f = new Fixture();
f.WriteComposer(Package(ComposerId, ComposerVersion, license: null), "(none)");
var errors = f.CheckComposer();
Assert(errors.Any(x => x.Contains("license", StringComparison.OrdinalIgnoreCase)),
"A missing license and the literal record value (none) were accepted");
}

static void CorruptNupkg()
{
using var f = new Fixture();
f.WriteComposer(Encoding.UTF8.GetBytes("not a zip archive"));
Assert(f.CheckComposer().Any(), "Corrupt nupkg produced no verification diagnostic");
}

static void MissingNuspec()
{
using var f = new Fixture();
f.WriteComposer(Zip(("file.txt", "no nuspec")));
Assert(f.CheckComposer().Any(), "Missing nuspec produced no verification diagnostic");
}

static void EmptyLicense()
{
using var f = new Fixture();
f.WriteComposer(Package(ComposerId, ComposerVersion, license: ""), "");
Assert(f.CheckComposer().Any(), "Empty license produced no verification diagnostic");
}

static void Clean(List<string> failures, string label) => Assert(failures.Count == 0,
label + " rejected: " + string.Join(" | ", failures));

static XElement Dependency(string version) =>
new("dependency", new XAttribute("id", ComposerId), new XAttribute("version", version));

static byte[] Package(string id, string version, string? license = "MIT", string payload = "original bytes",
XElement? dependencies = null)
{
var metadata = new XElement("metadata", new XElement("id", id), new XElement("version", version),
new XElement("authors", "Review fixture"), new XElement("description", "Synthetic test package"),
license is null ? null : new XElement("license", new XAttribute("type", "expression"), license),
new XElement("repository", new XAttribute("type", "git"), new XAttribute("url", "https://example.invalid/repo"),
new XAttribute("commit", Commit)),
dependencies ?? new XElement("dependencies", Dependency(ComposerVersion)));
// Use the conventional nuspec namespace.
var root = new XElement("package", metadata);
XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
foreach (var element in root.DescendantsAndSelf()) element.Name = ns + element.Name.LocalName;
return Zip(($"{id}.nuspec", root.ToString()), (Emitter, payload), (ComposerDll, payload));
}

static byte[] Zip(params (string Path, string Content)[] entries)
{
using var memory = new MemoryStream();
using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
{
foreach (var (path, content) in entries)
{
using var stream = zip.CreateEntry(path).Open();
using var writer = new StreamWriter(stream, new UTF8Encoding(false));
writer.Write(content);
}
}
return memory.ToArray();
}

sealed class Fixture : IDisposable
{
readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("packcheck-review-");
public string Root => temp.FullName;
public string Cache => Path.Combine(Root, "cache");
string Feed => Path.Combine(Root, "nuget-local");

public Fixture() { Directory.CreateDirectory(Feed); Directory.CreateDirectory(Cache); }
public void Dispose() => temp.Delete(true);

public void WriteCache(string id, string version, byte[] bytes)
{
var path = Path.Combine(Cache, id.ToLowerInvariant(), version, $"{id.ToLowerInvariant()}.{version}.nupkg");
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
File.WriteAllBytes(path, bytes);
// Supply extracted assets too, so unrelated integrity fixes do not invalidate normal fixtures.
try
{
using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
archive.ExtractToDirectory(Path.GetDirectoryName(path)!, overwriteFiles: true);
}
catch (InvalidDataException) { /* deliberately corrupt package fixture */ }
}

public void WriteComposer(byte[] bytes, string license = "MIT")
{
WriteCache(ComposerId, ComposerVersion, bytes);
WriteRecord(ComposerId, ComposerVersion, bytes, "license=" + license);
}

public void WriteJson(byte[] bytes)
{
File.WriteAllBytes(Path.Combine(Feed, $"{JsonId}.{Version}.nupkg"), bytes);
WriteCache(JsonId, Version, bytes);
WriteRecord(JsonId, Version, bytes, "commit=" + Commit);
}

void WriteRecord(string id, string version, byte[] bytes, string extra) =>
File.WriteAllLines(Path.Combine(Feed, id + ".source"),
new[] { "version=" + version, "sha256=" + Convert.ToHexStringLower(SHA256.HashData(bytes)),
"sha512=" + Convert.ToBase64String(SHA512.HashData(bytes)), extra });

public List<string> CheckComposer()
{
var failures = new List<string>();
ComposerRecord.Check(Root, ComposerVersion, Cache, failures);
return failures;
}

public List<string> CheckJson()
{
var failures = new List<string>();
WithCache(() => JsonLite.Check(Root, Version, ComposerVersion, failures));
return failures;
}

public void WithCache(Action action)
{
string? before = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
try { Environment.SetEnvironmentVariable("NUGET_PACKAGES", Cache); action(); }
finally { Environment.SetEnvironmentVariable("NUGET_PACKAGES", before); }
}
}
}
