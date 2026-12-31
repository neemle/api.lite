"""Throwaway QA probes for APIL-40. Never merged.

Each host is built with the packed package in up to three modes and the generated files and diagnostics are compared.
M = default in-compiler mode, P = ApiLitePreCompile with peers read, O = ApiLitePreCompile with reading off.
Nothing here stops the run: every result is printed as a RESULT line and summarised at the end.
"""
import os
import re
import shutil
import subprocess
import sys
import traceback

WORK = os.environ["QA_WORK"]
FEEDS = os.environ["QA_FEEDS"]
HEAD = os.environ.get("QA_HEAD_VERSION", "0.1.0-qahead.1")
BASE = os.environ.get("QA_BASE_VERSION", "0.1.0-qabase.1")
REPO = os.environ.get("QA_REPO", "")
MSBUILD = os.environ.get("QA_MSBUILD", "")
SUMMARY = []

DIAG = re.compile(r"^(?:(?P<file>.+?)\((?P<line>\d+),(?P<col>\d+)\)|(?P<origin>.*?)) ?: "
                  r"(?P<kind>warning|error) (?P<code>[A-Za-z]+\d+) ?: (?P<text>.*?)(?: \[[^\]]*\])?$")


def say(text=""):
    print(text, flush=True)


def result(probe, text):
    line = f"RESULT {probe}: {text}"
    SUMMARY.append(line)
    say(line)


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def nuget_config(folder):
    sources = "".join(f'<add key="{name}" value="{os.path.join(FEEDS, name)}" />'
                      for name in ("head", "base", "linq") if os.path.isdir(os.path.join(FEEDS, name)))
    mapping = ""
    for name in ("head", "base", "linq"):
        if not os.path.isdir(os.path.join(FEEDS, name)):
            continue
        pattern = "Neemle.LinqLite" if name == "linq" else "Neemle.ApiLite"
        mapping += f'<packageSource key="{name}"><package pattern="{pattern}" /></packageSource>'
    write(os.path.join(folder, "nuget.config"),
          '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear />' + sources
          + '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>'
          + "<packageSourceMapping>" + mapping
          + '<packageSource key="nuget.org"><package pattern="*" /></packageSource></packageSourceMapping>'
          + "</configuration>")


def host(name, files, version=HEAD, sdk="Microsoft.NET.Sdk.Web", props="", items="", packages=(), peers=(),
         targets=""):
    folder = os.path.join(WORK, "hosts", name)
    shutil.rmtree(folder, ignore_errors=True)
    os.makedirs(folder)
    refs = "".join(f'<PackageReference Include="{p}" Version="{v}" />' for p, v in packages)
    analyzers = "".join(f'<Analyzer Include="{p}" />' for p in peers if p)
    framework = "" if sdk.endswith(".Web") else '<FrameworkReference Include="Microsoft.AspNetCore.App" />'
    write(os.path.join(folder, "Host.csproj"), f"""<Project Sdk="{sdk}">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Library</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
    <CompilerGeneratedFilesOutputPath>$(MSBuildProjectDirectory)/gen</CompilerGeneratedFilesOutputPath>
    {props}
  </PropertyGroup>
  <ItemGroup>
    <Compile Remove="gen/**" />
    {framework}
    <PackageReference Include="Neemle.ApiLite" Version="{version}" />
    {refs}
    {analyzers}
    {items}
  </ItemGroup>
</Project>
""")
    if targets:
        write(os.path.join(folder, "Directory.Build.targets"), f"<Project>{targets}</Project>")
    for file, text in files.items():
        write(os.path.join(folder, file), text)
    nuget_config(folder)
    return folder


def build(folder, mode, extra=(), shared=False, msbuild=None, clean=True):
    for sub in ("bin", "obj", "gen") if clean else ():
        shutil.rmtree(os.path.join(folder, sub), ignore_errors=True)
    args = [] if mode == "M" else ["-p:ApiLitePreCompile=true"]
    if mode == "O":
        args.append("-p:ApiLitePreCompileReadPeers=false")
    common = ["-p:Configuration=Release", "-v:q", "-nologo", "-nodeReuse:false",
              f"-p:UseSharedCompilation={'true' if shared else 'false'}"]
    if msbuild or MSBUILD:
        command = [msbuild or MSBUILD, "Host.csproj", "-restore", *common, *args, *extra]
    else:
        command = ["dotnet", "build", *common, *args, *extra]
    try:
        done = subprocess.run(command, cwd=folder, capture_output=True, text=True, encoding="utf-8",
                              errors="replace", timeout=420)
        code, output = done.returncode, done.stdout + done.stderr
    except subprocess.TimeoutExpired:
        code, output = 999, "TIMEOUT"
    diags = []
    for line in output.splitlines():
        match = DIAG.match(line.strip())
        if not match:
            continue
        where = os.path.basename((match["file"] or match["origin"] or "").strip())
        entry = (match["kind"], match["code"], where, match["text"][:400])
        if entry not in diags:
            diags.append(entry)
    return {"exit": code, "diags": diags, "files": generated(folder, mode), "output": output, "folder": folder}


def generated(folder, mode):
    files = {}
    roots = []
    if mode == "M":
        roots.append(os.path.join(folder, "gen", "Neemle.ApiLite.Generator"))
    else:
        for current, dirs, _ in os.walk(os.path.join(folder, "obj")):
            if os.path.basename(current) == "generated" and "Neemle.ApiLite.Generator" in dirs:
                roots.append(os.path.join(current, "Neemle.ApiLite.Generator"))
    for root in roots:
        for current, _, names in os.walk(root):
            for name in names:
                path = os.path.join(current, name)
                with open(path, encoding="utf-8-sig", errors="replace") as handle:
                    text = handle.read().replace("\r\n", "\n")
                files[os.path.relpath(path, root).replace("\\", "/")] = text
    return files


def codes(run, only=None):
    found = [f"{k} {c}" for k, c, _, _ in run["diags"] if only is None or c.startswith(only)]
    counted = {}
    for item in found:
        counted[item] = counted.get(item, 0) + 1
    return ", ".join(f"{k} x{v}" if v > 1 else k for k, v in sorted(counted.items())) or "none"


def describe(probe, label, run, show=12):
    result(probe, f"{label}: exit {run['exit']}, {len(run['files'])} ApiLite file(s), diagnostics: {codes(run)}")
    for kind, code, where, text in run["diags"][:show]:
        say(f"    {label} {kind} {code} {where}: {text}")
    if run["exit"] != 0 and not run["diags"]:
        say("\n".join(run["output"].splitlines()[-30:]))


def compare(probe, label, expected, actual, show=14):
    a, b = expected["files"], actual["files"]
    differing = [n for n in sorted(set(a) | set(b)) if a.get(n) != b.get(n)]
    if not differing:
        result(probe, f"{label}: IDENTICAL ({len(a)} file(s))")
        return True
    result(probe, f"{label}: DIFFERENT in {len(differing)} of {len(set(a) | set(b))}: {', '.join(differing)}")
    import difflib
    shown = 0
    for name in differing:
        lines = list(difflib.unified_diff(a.get(name, "").splitlines(), b.get(name, "").splitlines(),
                                          "expected/" + name, "actual/" + name, lineterm="", n=0))
        for line in lines[:show]:
            say("    " + line[:260])
        shown += 1
        if shown == 4:
            break
    return False


# ---------------------------------------------------------------------------------------------------------------------
# Peers

PEER_PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <Nullable>disable</Nullable>
    <IsRoslynComponent>true</IsRoslynComponent>
    <EnforceExtendedAnalyzerRules>false</EnforceExtendedAnalyzerRules>
    <NuGetAudit>false</NuGetAudit>
    <NoWarn>RS1035;RS1036;RS1038;RS1041;RS2008</NoWarn>
    <AssemblyName>__NAME__</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="__ROSLYN__" PrivateAssets="all" />
    __REFS__
  </ItemGroup>
</Project>
"""


def cs(text):
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"').replace("\r", "").replace("\n", "\\n") + '"'


def generator(body, type_name="PeerGenerator", members=""):
    return f"""using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

[Generator]
public sealed class {type_name} : IIncrementalGenerator
{{
    {members}
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {{
        {body}
    }}
}}
"""


def running(statements, type_name="PeerGenerator", members=""):
    return generator("context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) => {\n"
                     + statements + "\n});", type_name, members)


def emitting(text, hint="Peer.g.cs"):
    return running(f"spc.AddSource({cs(hint)}, {cs(text)});")


def peer(name, source, roslyn="4.8.0", refs=""):
    folder = os.path.join(WORK, "peers", name)
    write(os.path.join(folder, name + ".csproj"),
          PEER_PROJECT.replace("__NAME__", name).replace("__ROSLYN__", roslyn).replace("__REFS__", refs))
    write(os.path.join(folder, "Generator.cs"), source)
    nuget_config(folder)
    done = subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo", "-nodeReuse:false"],
                          cwd=folder, capture_output=True, text=True, timeout=420)
    dll = os.path.join(folder, "bin", "Release", "netstandard2.0", name + ".dll")
    if done.returncode != 0 or not os.path.exists(dll):
        result("peer", f"{name} did not build:\n" + "\n".join((done.stdout + done.stderr).splitlines()[-25:]))
        return None
    return dll


# ---------------------------------------------------------------------------------------------------------------------
# Hosts

LIMIT_HOST = """using Neemle.ApiLite;
using Supplied;

namespace Probe;

[ApiController("limited")]
public sealed class Rows
{
    [Get("find")]
    public Task<Outcome<int>> Find([ApiParam("q", MaxLength = Texts.N)] string q) =>
        throw new NotImplementedException();
}
"""


def constant(value):
    return f"namespace Supplied {{ public static class Texts {{ public const int N = {value}; }} }}\n"


SITES_HOST = """#nullable enable
using System;
using System.Threading.Tasks;
using Neemle.ApiLite;
using Neemle.ApiLite.Validation;
using Supplied;

namespace Probe;

public sealed record Row(int A);

public static class RowView
{
    public static string Render(Row row) => "row";
}

public sealed record Body(
    [property: MaxLength(K.N)] string Name,
    [property: Minimum(K.Lo), Maximum(K.Hi)] int Size,
    [property: Pattern(K.Re)] string Code,
    [property: OneOf("z", K.A)] string Pick,
    Hue Hue = Hue.Green,
    long Big = K.Big,
    bool Flag = K.Yes,
    string? Note = K.A);

public sealed partial class Derived { public string? Own { get; set; } }

public sealed partial class Piece
{
    public partial string? Label { get; set; }
}

public sealed class Envelope
{
    [McpSchemaConst("alpha")] public string Kind => K.A;
}

[ApiController(K.Prefix)]
public sealed class Rows
{
    [Get(K.Route)]
    public Task<Outcome<Row>> Find([ApiParam(K.Desc)] string q, Hue hue) => throw new NotImplementedException();

    [Get("envelope")]
    public Task<Outcome<Envelope>> Wrapped() => throw new NotImplementedException();

    [Post("add")]
    public Task<Outcome<Row>> Add(Body body) => throw new NotImplementedException();

    [Post("derived")]
    public Task<Outcome<Derived>> Take(Derived body) => throw new NotImplementedException();

    [Post("piece")]
    public Task<Outcome<Row>> Put(Piece body) => throw new NotImplementedException();

    [Post("made")]
    public Task<Outcome<Made>> Build(Made body) => throw new NotImplementedException();

    [Authorize(Scheme = K.Scheme)]
    [Delete("{id}")]
    public Task<Outcome<Row>> Remove(int id) => throw new NotImplementedException();
}

public sealed class Tools
{
    [McpTool(K.Tool, Description = K.Desc, Mask = K.Mask, View = typeof(RowView))]
    public Task<Outcome<Row>> Make(Body body) => throw new NotImplementedException();
}
"""

SITES_SUPPLIED = """#nullable enable
namespace Supplied
{
    public static class K
    {
        public const string Prefix = "sites";
        public const string Route = "find/{q}";
        public const string Desc = "the query";
        public const string Tool = "sites.make";
        public const string Mask = "not now";
        public const string Scheme = "Bearer";
        public const string A = "alpha";
        public const string Re = "^[a-z]+$";
        public const int N = 5;
        public const long Lo = 2;
        public const long Hi = 9;
        public const long Big = 77;
        public const bool Yes = true;
    }

    public enum Hue { Red, Green }
}

namespace Probe
{
    public class Ancestor { public string? Inherited { get; set; } }

    public sealed partial class Derived : Ancestor { }

    public sealed record Made(string X, int Y = 4);

    public sealed partial class Piece
    {
        private string? label;

        [Neemle.ApiLite.Validation.Required]
        public partial string? Label { get => label; set => label = value; }
    }

    [Neemle.ApiLite.ApiController("made-by-peer")]
    public sealed class Generated
    {
        [Neemle.ApiLite.Get("x")]
        public System.Threading.Tasks.Task<Neemle.ApiLite.Outcome<Made>> X() =>
            throw new System.NotImplementedException();
    }
}
"""


def sites():
    dll = peer("QaSites", emitting(SITES_SUPPLIED))
    twin = build(host("sites-twin", {"Host.cs": SITES_HOST, "Supplied.cs": SITES_SUPPLIED}), "P")
    read = build(host("sites-read", {"Host.cs": SITES_HOST}, peers=[dll]), "P")
    describe("sites", "twin P", twin)
    describe("sites", "peer P", read)
    compare("sites", "peer values at other sites: peer P against twin P", twin, read)
    compiler_twin = build(os.path.join(WORK, "hosts", "sites-twin"), "M")
    describe("sites", "twin M", compiler_twin)
    compare("sites", "twin M against twin P (parity without a peer)", compiler_twin, twin)


def differ(probe, peer_name, source, host_source, supplied, props="", title=""):
    dll = peer(peer_name, source)
    twin = build(host(probe + "-twin", {"Host.cs": host_source, "Supplied.cs": supplied}, props=props), "P")
    folder = host(probe + "-read", {"Host.cs": host_source}, props=props, peers=[dll])
    read = build(folder, "P")
    describe(probe, "twin P", twin)
    describe(probe, "peer P", read)
    compare(probe, f"{title}: peer P against twin P", twin, read)
    return folder, twin, read


def encoding():
    text = "namespace Supplied { public static class Texts { public const int N = 3; } }"
    source = running("""var tree = compilation.SyntaxTrees.First(t => t.FilePath.EndsWith("Host.cs"));
spc.AddSource("Peer.g.cs", SourceText.From(""" + cs(text) + """, tree.Encoding));""")
    folder, _, _ = differ("encoding", "QaEncoding", source, LIMIT_HOST, constant(3),
                          title="a peer that writes its text with the source tree's encoding")
    plain = build(folder, "M")
    describe("encoding", "peer M (the host compiles today in the compiler)", plain)
    strict = ["-p:TreatWarningsAsErrors=true", "-p:MSBuildTreatWarningsAsErrors=true"]
    describe("encoding", "peer P, warnings as errors", build(folder, "P", strict))
    describe("encoding", "peer O, warnings as errors", build(folder, "O", strict))
    describe("encoding", "peer M, warnings as errors", build(folder, "M", strict))
    only = build(folder, "P", ["-p:TreatWarningsAsErrors=true"])
    describe("encoding", "peer P, TreatWarningsAsErrors only", only)


def optimization():
    source = running("""var n = compilation.Options.OptimizationLevel == OptimizationLevel.Release ? 3 : 7;
spc.AddSource("Peer.g.cs", "namespace Supplied { public static class Texts { public const int N = " + n + "; } }");""")
    differ("optimization", "QaOptimization", source, LIMIT_HOST, constant(3),
           title="a peer whose value follows the optimization level, Release build")


def version():
    host_source = LIMIT_HOST.replace('[ApiParam("q", MaxLength = Texts.N)]', "[ApiParam(Texts.V)]")
    source = running("""var v = compilation.Assembly.Identity.Version.ToString();
spc.AddSource("Peer.g.cs", "namespace Supplied { public static class Texts { public const string V = \\"" + v
    + "\\"; } }");""")
    supplied = 'namespace Supplied { public static class Texts { public const string V = "2.3.4.0"; } }\n'
    differ("version", "QaVersion", source, host_source, supplied, props="<Version>2.3.4</Version>",
           title="a peer that reads the assembly version")


def cancelled():
    good = peer("QaGood", emitting(constant(3)))
    thrower = peer("QaCancel", running('throw new OperationCanceledException("planted");'))
    allow = "<ApiLiteAllowGeneratorFailure>true</ApiLiteAllowGeneratorFailure>"
    folder = host("cancel", {"Host.cs": LIMIT_HOST}, props=allow, peers=[thrower, good])
    for mode in ("M", "P"):
        run = build(folder, mode)
        describe("cancel", f"peer that throws OperationCanceledException, {mode}", run)
        if run["exit"] != 0:
            say("\n".join(run["output"].splitlines()[-25:]))


def console():
    good = peer("QaGood2", emitting(constant(3)))
    noisy = peer("QaNoisy", running("""Console.WriteLine("StandIn : error SI001: noisy on stdout");
Console.Error.WriteLine("error: noisy on stderr");"""))
    folder = host("console", {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}, peers=[noisy])
    describe("console", "a peer that prints to the console, M with the compiler server", build(folder, "M", shared=True))
    describe("console", "the same, M without the compiler server", build(folder, "M"))
    describe("console", "the same, P", build(folder, "P"))
    describe("console", "the same, O", build(folder, "O"))


def once():
    source = running("""if (System.Threading.Interlocked.Exchange(ref done, 1) == 0)
    spc.AddSource("Peer.g.cs", """ + cs(constant(3)) + ");", members="static int done;")
    differ("once", "QaOnce", source, LIMIT_HOST, constant(3),
           title="a peer that emits only the first time its process runs it")


def never():
    good = peer("QaGood3", emitting("namespace Supplied { public static class Other { public const int M = 4; } }"))
    moving = peer("QaMoving", running("""spc.AddSource("Peer.g.cs",
    "namespace Supplied { public static class Texts { public const string V = \\"" + Guid.NewGuid() + "\\"; } }");"""))
    host_source = LIMIT_HOST.replace('[ApiParam("q", MaxLength = Texts.N)]', "[ApiParam(Texts.V, MaxLength = Other.M)]")
    folder = host("never", {"Host.cs": host_source}, peers=[moving, good])
    off = build(folder, "O")
    read = build(folder, "P")
    describe("never", "O", off)
    describe("never", "P", read)
    compare("never", "never-settling peer: P against O", off, read)
    describe("never", "P, TreatWarningsAsErrors", build(folder, "P", ["-p:TreatWarningsAsErrors=true"]))


def broken():
    good = peer("QaGood4", emitting(constant(3)))
    bad = [
        peer("QaCtor", running("", members='public PeerGenerator() => throw new InvalidOperationException("ctor");')),
        peer("QaInit", generator('throw new InvalidOperationException("init");')),
        peer("QaHint", running('spc.AddSource("a.g.cs", "//1"); spc.AddSource("a.g.cs", "//2");')),
        peer("QaBadHint", running('spc.AddSource("..\\\\..\\\\x?.cs", "//1");')),
        peer("QaEmptyRef", running("""var x = compilation.GetTypeByMetadataName("No.Such").Name;""")),
        peer("QaDiag", running("""spc.ReportDiagnostic(Diagnostic.Create(new DiagnosticDescriptor(
    "QAPEER1", "t", "peer says", "c", DiagnosticSeverity.Warning, true), Location.None));""")),
    ]
    empty = os.path.join(WORK, "peers", "empty", "Zero.dll")
    write(empty, "")
    allow = "<ApiLiteAllowGeneratorFailure>true</ApiLiteAllowGeneratorFailure>"
    folder = host("broken", {"Host.cs": LIMIT_HOST}, props=allow, peers=[*bad, empty, good])
    twin = build(host("broken-twin", {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}), "P")
    compiler = build(folder, "M")
    read = build(folder, "P")
    describe("broken", "M", compiler, show=30)
    describe("broken", "P", read, show=30)
    compare("broken", "good peer beside broken ones: P against twin", twin, read)


def dependencies():
    def library(name, version, value):
        folder = os.path.join(WORK, "libs", name + version)
        write(os.path.join(folder, name + ".csproj"), f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>netstandard2.0</TargetFramework><AssemblyName>{name}</AssemblyName>
    <Version>{version}</Version></PropertyGroup>
</Project>
""")
        write(os.path.join(folder, "Lib.cs"),
              f"namespace Private_{name} {{ public static class V {{ public static int Value() => {value}; }} }}\n")
        nuget_config(folder)
        subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo"], cwd=folder, check=True,
                       capture_output=True, timeout=300)
        return os.path.join(folder, "bin", "Release", "netstandard2.0", name + ".dll")

    one = library("Shared", "1.0.0", 3)
    two = library("Shared", "2.0.0", 4)
    composer = library("Neemle.CSharpComposer", "9.0.0", 5)
    peers = []
    for name, lib, ns, member in (("QaDepA", one, "Shared", "A"), ("QaDepB", two, "Shared", "B"),
                                  ("QaDepC", composer, "Neemle.CSharpComposer", "C")):
        source = running(f"""spc.AddSource("{member}.g.cs",
    "namespace Supplied {{ public static class {member} {{ public const int N = " + Private_{ns}.V.Value() + "; }} }}");""")
        dll = peer(name, source, refs=f'<Reference Include="{lib}" />')
        shutil.copy(lib, os.path.dirname(dll))
        peers.append(dll)
    host_source = """using Neemle.ApiLite;
using Supplied;

namespace Probe;

[ApiController("deps")]
public sealed class Rows
{
    [Get("find")]
    public Task<Outcome<int>> Find(
        [ApiParam("a", MaxLength = A.N)] string a, [ApiParam("b", MaxLength = B.N)] string b,
        [ApiParam("c", MaxLength = C.N)] string c) => throw new NotImplementedException();
}
"""
    supplied = "".join(f"namespace Supplied {{ public static class {m} {{ public const int N = {v}; }} }}\n"
                       for m, v in (("A", 3), ("B", 4), ("C", 5)))
    twin = build(host("deps-twin", {"Host.cs": host_source, "Supplied.cs": supplied}), "P")
    folder = host("deps-read", {"Host.cs": host_source}, peers=peers)
    read = build(folder, "P")
    describe("deps", "P", read)
    compare("deps", "private dependencies of one simple name: P against twin", twin, read)
    describe("deps", "M", build(folder, "M"))


# ---------------------------------------------------------------------------------------------------------------------
# Real generators

def real(probe, files, packages=(), props="", items="", sdk="Microsoft.NET.Sdk.Web", strict=False, peers=()):
    folder = host(probe, files, packages=packages, props=props, items=items, sdk=sdk, peers=peers)
    runs = {mode: build(folder, mode) for mode in ("M", "O", "P")}
    for mode, run in runs.items():
        describe(probe, mode, run)
    compare(probe, "O against P", runs["O"], runs["P"])
    compare(probe, "M against O", runs["M"], runs["O"])
    if strict or runs["P"]["exit"] != runs["O"]["exit"] or codes(runs["P"]) != codes(runs["O"]):
        for mode in ("O", "P"):
            describe(probe, mode + " with TreatWarningsAsErrors", build(folder, mode, ["-p:TreatWarningsAsErrors=true"]))
    return runs


HEADER = """using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace Probe;

"""


def mvvm():
    real("mvvm", {"Host.cs": """using CommunityToolkit.Mvvm.ComponentModel;
""" + HEADER + """public sealed partial class Note : ObservableObject
{
    [ObservableProperty] private string? _title;

    public int Id { get; set; }
}

[ApiController("notes")]
public sealed class Notes
{
    [Post("add")] public Task<Outcome<Note>> Add(Note body) => throw new NotImplementedException();
}
"""}, packages=[("CommunityToolkit.Mvvm", "8.4.2")], strict=True)


def vogen():
    real("vogen", {"Host.cs": """using Vogen;
""" + HEADER + """[ValueObject<int>]
public readonly partial struct CustomerId;

[ValueObject<string>]
public partial class Email;

public sealed record Order(CustomerId Customer, Email Mail, int Count);

[ApiController("orders")]
public sealed class Orders
{
    [Post("add")] public Task<Outcome<Order>> Add(Order body) => throw new NotImplementedException();
    [Get("find")] public Task<Outcome<int>> Find(CustomerId customer) => throw new NotImplementedException();
}
"""}, packages=[("Vogen", "8.0.7")])
    real("vogen-response", {"Host.cs": """using Vogen;
""" + HEADER + """[ValueObject<int>]
public readonly partial struct CustomerId;

public sealed record Order(CustomerId Customer, int Count);

[ApiController("orders")]
public sealed class Orders
{
    [Get("find")] public Task<Outcome<Order>> Find(int id) => throw new NotImplementedException();
}
"""}, packages=[("Vogen", "8.0.7")])


def strongly():
    real("stronglytypedid", {"Host.cs": """using StronglyTypedIds;
""" + HEADER + """[StronglyTypedId]
public readonly partial struct TicketId;

public sealed record Ticket(TicketId Id, string Title);

[ApiController("tickets")]
public sealed class Tickets
{
    [Post("add")] public Task<Outcome<Ticket>> Add(Ticket body) => throw new NotImplementedException();
    [Get("find")] public Task<Outcome<int>> Find(TicketId id) => throw new NotImplementedException();
}
"""}, packages=[("StronglyTypedId", "1.0.0-beta08")])


def mapperly():
    real("mapperly", {"Host.cs": """using Riok.Mapperly.Abstractions;
""" + HEADER + """public sealed class Car { public string? Make { get; set; } public int Seats { get; set; } }

public sealed class CarDto { public string? Make { get; set; } public int Seats { get; set; } }

[Mapper]
public static partial class Cars
{
    public static partial CarDto Map(Car car);
}

[ApiController("cars")]
public sealed class Rows
{
    [Post("add")] public Task<Outcome<CarDto>> Add(Car body) => throw new NotImplementedException();
}
"""}, packages=[("Riok.Mapperly", "4.3.1")])


def mediator():
    real("mediator", {"Host.cs": """using Mediator;
using Microsoft.Extensions.DependencyInjection;
""" + HEADER + """public sealed record Ping(string Name) : IRequest<Pong>;

public sealed record Pong(string Name);

public sealed class PingHandler : IRequestHandler<Ping, Pong>
{
    public ValueTask<Pong> Handle(Ping request, CancellationToken cancellationToken) => new(new Pong(request.Name));
}

public static class Setup
{
    public static void Add(IServiceCollection services) => services.AddMediator();
}

[ApiController("pings")]
public sealed class Pings(IMediator mediator)
{
    [Post("add")] public async Task<Outcome<Pong>> Add(Ping body) => Outcome<Pong>.Ok(await mediator.Send(body));
}
"""}, packages=[("Mediator.SourceGenerator", "3.0.2"), ("Mediator.Abstractions", "3.0.2")])


def refit():
    real("refit", {"Host.cs": HEADER + """public sealed record Repo(string Name, int Stars);

public interface IHub
{
    [Refit.Get("/repos/{name}")]
    Task<Repo> Find(string name);
}

[ApiController("repos")]
public sealed class Repos
{
    [Post("add")] public Task<Outcome<Repo>> Add(Repo body) => throw new NotImplementedException();
}
"""}, packages=[("Refit", "8.0.0")])


def enums():
    real("enumgenerators", {"Host.cs": """using NetEscapades.EnumGenerators;
""" + HEADER + """[EnumExtensions]
public enum Shade { Light, Dark }

public sealed record Paint(Shade Shade);

[ApiController("paints")]
public sealed class Paints
{
    [Post("add")] public Task<Outcome<Paint>> Add(Paint body) => throw new NotImplementedException();
}
"""}, packages=[("NetEscapades.EnumGenerators", "1.0.0-beta21")])


def memorypack():
    real("memorypack", {"Host.cs": """using MemoryPack;
""" + HEADER + """[MemoryPackable]
public sealed partial class Packet
{
    public string? Name { get; set; }
    public int[]? Values { get; set; }
}

[ApiController("packets")]
public sealed class Packets
{
    [Post("add")] public Task<Outcome<Packet>> Add(Packet body) => throw new NotImplementedException();
}
"""}, packages=[("MemoryPack", "1.21.4")])


def autoconstructor():
    real("autoconstructor", {"Host.cs": HEADER + """public sealed class Store { }

[ApiController("stored")]
[AutoConstructor]
public sealed partial class Stored
{
    private readonly Store store;

    [Get("find")] public Task<Outcome<int>> Find() => Task.FromResult(Outcome<int>.Ok(store.GetHashCode()));
}
"""}, packages=[("AutoConstructor", "5.6.0")])


def options():
    real("options-binder", {"Host.cs": """using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
""" + HEADER + """public sealed class Settings
{
    [System.ComponentModel.DataAnnotations.Required] public string? Name { get; set; }
}

[OptionsValidator]
public sealed partial class SettingsValidator : IValidateOptions<Settings> { }

public static class Setup
{
    public static void Add(IServiceCollection services, IConfiguration configuration) =>
        services.Configure<Settings>(configuration.GetSection("s"));
}

[ApiController("settings")]
public sealed class Rows
{
    [Post("add")] public Task<Outcome<Settings>> Add(Settings body) => throw new NotImplementedException();
}
"""}, props="<EnableConfigurationBindingGenerator>true</EnableConfigurationBindingGenerator>", strict=True)


def linq():
    if not os.path.isdir(os.path.join(FEEDS, "linq")):
        result("linq", "no linq.lite package was built")
        return
    packages = [f for f in os.listdir(os.path.join(FEEDS, "linq")) if f.endswith(".nupkg")]
    version_found = packages[0][len("Neemle.LinqLite."):-len(".nupkg")]
    real("linq", {"Host.cs": HEADER + """public sealed record Sum(int Total);

[ApiController("sums")]
public sealed class Sums
{
    [Get("find")]
    public Task<Outcome<Sum>> Find(int top)
    {
        var numbers = new[] { 1, 2, 3, 4, 5 };
        var total = numbers.Where(n => n < top).Select(n => n * 2).Sum();
        return Task.FromResult(Outcome<Sum>.Ok(new Sum(total)));
    }
}
"""}, packages=[("Neemle.LinqLite", version_found)], strict=True)


# ---------------------------------------------------------------------------------------------------------------------
# Byte identity against the base package, CS9144, and the bincore-absent fallback

FRAMEWORK_HOST = """using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace Probe;

public sealed record Row(int A);

public sealed record Put([property: MaxLength(3)] string Tag);

[JsonSerializable(typeof(Row))]
[JsonSerializable(typeof(Put))]
public partial class Context : JsonSerializerContext;

public static partial class Texts
{
    [GeneratedRegex("^a+$")]
    public static partial Regex As();

    [LoggerMessage(Level = LogLevel.Information, Message = "hello {Name}")]
    public static partial void Hello(ILogger logger, string name);
}

[ApiController("framed")]
public sealed class Rows
{
    [Post("save")]
    public Task<Outcome<Row>> Save(Put put) => throw new NotImplementedException();

    [Put("swap/{id}")]
    public Task<Outcome<Row>> Swap(int id, Put put) => throw new NotImplementedException();

    [Authorize]
    [Delete("{id}")]
    public Task<Outcome<Row>> Remove(int id) => throw new NotImplementedException();

    [Authorize(Scheme = "Bearer")]
    [Get("find")]
    public Task<Outcome<Row>> Find(int id) => throw new NotImplementedException();

    [McpTool("framed.make", Description = "d", Mask = "m", View = typeof(RowView))]
    [Get("make")]
    public Task<Outcome<Row>> Make([ApiParam("who")] string name) => throw new NotImplementedException();
}

public static class RowView
{
    public static string Render(Row row) => "row";
}
"""

VIEW = "<p>view</p>\n@code { int count = 1; }\n"


def demo_files(demo):
    folder = os.path.join(REPO, demo)
    files = {}
    for name in os.listdir(folder):
        if name.endswith(".cs"):
            with open(os.path.join(folder, name), encoding="utf-8") as handle:
                files[name] = handle.read()
    return files


def identity():
    hosts = {
        "framework": ({"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}, ""),
        "framework-rdg": ({"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW},
                          "<EnableRequestDelegateGenerator>true</EnableRequestDelegateGenerator>"),
        "framework-stj": ({"Host.cs": FRAMEWORK_HOST}, "<ApiLiteJson>stj</ApiLiteJson>"),
        "sites-source": ({"Host.cs": SITES_HOST, "Supplied.cs": SITES_SUPPLIED}, ""),
        "demo": (demo_files("demo"), "<PublishAot>true</PublishAot><RootNamespace>ApiLiteDemo</RootNamespace>"
                                     "<OutputType>Exe</OutputType><AssemblyName>ApiLiteDemo</AssemblyName>"),
        "demo-phone": (demo_files("demo-phone"), "<PublishAot>true</PublishAot><OutputType>Exe</OutputType>"),
    }
    for name, (files, props) in hosts.items():
        packages = []
        if name == "demo-phone":
            project = [f for f in os.listdir(os.path.join(REPO, "demo-phone")) if f.endswith(".csproj")][0]
            with open(os.path.join(REPO, "demo-phone", project), encoding="utf-8") as handle:
                packages = [(p, v) for p, v in re.findall(r'Include="([^"]+)" Version="([^"]+)"', handle.read())
                            if p != "Neemle.ApiLite"]
        probe = "identity-" + name
        base_folder = host(name + "-base", files, version=BASE, props=props, packages=packages)
        base_m = build(base_folder, "M")
        base_p = build(base_folder, "P")
        head_folder = host(name + "-head", files, props=props, packages=packages)
        head_m = build(head_folder, "M")
        head_o = build(head_folder, "O")
        head_p = build(head_folder, "P")
        for label, run in (("base M", base_m), ("head M", head_m), ("base P", base_p), ("head O", head_o),
                           ("head P", head_p)):
            describe(probe, label, run, show=4)
        compare(probe, "default mode, base against head", base_m, head_m)
        compare(probe, "pre-compile, base against head with reading off", base_p, head_o, show=6)
        compare(probe, "head, reading off against reading on", head_o, head_p, show=6)


def stj_aot():
    props = "<ApiLiteJson>stj</ApiLiteJson><PublishAot>true</PublishAot>"
    head = host("aot-head", {"Host.cs": FRAMEWORK_HOST}, props=props)
    for mode in ("M", "O", "P"):
        describe("stj-aot", "head " + mode, build(head, mode))
    base = host("aot-base", {"Host.cs": FRAMEWORK_HOST}, version=BASE, props=props)
    base_m = build(base, "M")
    describe("stj-aot", "base M", base_m)
    describe("stj-aot", "base P (the defect)", build(base, "P"), show=4)
    compare("stj-aot", "in-compiler output, base against head", base_m, build(head, "M"))


NO_BINCORE = """<Target Name="QaHideBincore" BeforeTargets="ApiLitePreCompile">
    <PropertyGroup>
      <_QaRoslyn>$(RoslynTargetsPath)</_QaRoslyn>
      <RoslynTargetsPath>$(MSBuildProjectDirectory)/no-roslyn</RoslynTargetsPath>
    </PropertyGroup>
  </Target>
  <Target Name="QaShowBincore" AfterTargets="ApiLitePreCompile">
    <PropertyGroup><RoslynTargetsPath>$(_QaRoslyn)</RoslynTargetsPath></PropertyGroup>
  </Target>"""


def options_text(folder):
    for current, _, names in os.walk(os.path.join(folder, "obj")):
        if "options.txt" in names:
            with open(os.path.join(current, "options.txt"), encoding="utf-8-sig") as handle:
                return handle.read()
    return ""


def no_bincore():
    plain = """using Neemle.ApiLite;

namespace Probe;

[ApiController("plain")]
public sealed class Rows
{
    [Get("find")] public Task<Outcome<int>> Find() => throw new NotImplementedException();
}
"""
    newer = peer("QaNewer", emitting(constant(3)), roslyn="4.14.0")
    older = peer("QaOlder", emitting(constant(3)))
    cases = {
        "plain-web": dict(files={"Host.cs": plain}),
        "framework-web": dict(files={"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}),
        "class-library": dict(files={"Host.cs": plain}, sdk="Microsoft.NET.Sdk"),
        "older-peer": dict(files={"Host.cs": LIMIT_HOST}, sdk="Microsoft.NET.Sdk", peers=[older]),
        "newer-peer": dict(files={"Host.cs": LIMIT_HOST}, sdk="Microsoft.NET.Sdk", peers=[newer]),
    }
    for name, case in cases.items():
        probe = "no-bincore-" + name
        folder = host(probe, targets=NO_BINCORE, **case)
        read = build(folder, "P")
        probes = [line for line in options_text(folder).splitlines() if line.startswith("ApiLiteRunnerProbe=")]
        result(probe, f"bincore probed: {any('bincore' in line for line in probes)}")
        describe(probe, "P without bincore", read, show=20)
        describe(probe, "P without bincore, TreatWarningsAsErrors",
                 build(folder, "P", ["-p:TreatWarningsAsErrors=true"]), show=6)
        describe(probe, "O", build(folder, "O"), show=4)


def newer_sdk():
    write(os.path.join(WORK, "hosts", "global.json"),
          '{"sdk":{"version":"11.0.100-alpha.1","rollForward":"latestMajor","allowPrerelease":true}}')
    done = subprocess.run(["dotnet", "--version"], cwd=os.path.join(WORK, "hosts"), capture_output=True, text=True)
    result("sdk11", f"SDK in use: {done.stdout.strip()} {done.stderr.strip()[:200]}")
    listed = subprocess.run(["dotnet", "--list-sdks"], capture_output=True, text=True)
    say(listed.stdout)
    good = peer("QaGood11", emitting(constant(3)))
    for name, case in {
        "plain": dict(files={"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}),
        "framework": dict(files={"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}),
        "peer": dict(files={"Host.cs": LIMIT_HOST}, peers=[good]),
    }.items():
        probe = "sdk11-" + name
        folder = host(probe, **case)
        for mode in ("M", "O", "P"):
            run = build(folder, mode)
            describe(probe, mode, run, show=8)
            if run["exit"] != 0:
                say("\n".join(run["output"].splitlines()[-15:]))
        describe(probe, "base P", build(host(probe + "-base", version=BASE, **case), "P"), show=8)


def windows():
    listed = subprocess.run(["dotnet", "--list-sdks"], capture_output=True, text=True)
    say(listed.stdout)
    newer = peer("QaNewerWin", emitting(constant(3)), roslyn="4.14.0")
    for name, case in {
        "framework": dict(files={"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}),
        "peer": dict(files={"Host.cs": LIMIT_HOST}, sdk="Microsoft.NET.Sdk", peers=[newer]),
    }.items():
        probe = "windows-" + name
        folder = host(probe, **case)
        for mode in ("M", "O", "P"):
            run = build(folder, mode)
            describe(probe, mode, run, show=12)
            if run["exit"] != 0:
                say("\n".join(run["output"].splitlines()[-20:]))
            if mode != "M":
                for line in options_text(folder).splitlines():
                    if line.startswith("ApiLiteRunnerProbe="):
                        say("    " + line)
        describe(probe, "P, TreatWarningsAsErrors", build(folder, "P", ["-p:TreatWarningsAsErrors=true"]), show=12)


# ---------------------------------------------------------------------------------------------------------------------
# Follow-up on the newer head

def signing():
    folder = os.path.join(WORK, "keys")
    os.makedirs(folder, exist_ok=True)
    pem, snk = os.path.join(folder, "k.pem"), os.path.join(folder, "k.snk")
    subprocess.run(["openssl", "genrsa", "-out", pem, "2048"], check=True, capture_output=True)
    subprocess.run(["openssl", "rsa", "-in", pem, "-outform", "MSBLOB", "-out", snk], check=True,
                   capture_output=True)
    source = running("""var n = compilation.Assembly.Identity.HasPublicKey ? 3 : 7;
spc.AddSource("Peer.g.cs", "namespace Supplied { public static class Texts { public const int N = " + n + "; } }");""")
    differ("signing", "QaSigning", source, LIMIT_HOST, constant(3),
           props=f"<SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>{snk}</AssemblyOriginatorKeyFile>",
           title="a peer that reads whether the assembly is strong-named")


INTERCEPTORS = """<InterceptorsNamespaces>
      $(InterceptorsNamespaces);
      Probe.Interceptors
    </InterceptorsNamespaces>"""


def interceptors():
    folder = host("interceptors", {"Host.cs": FRAMEWORK_HOST}, props=INTERCEPTORS)
    for mode in ("M", "O", "P"):
        run = build(folder, mode)
        describe("interceptors", "multi-line InterceptorsNamespaces, " + mode, run, show=6)
        if run["exit"] != 0:
            say("\n".join(run["output"].splitlines()[-15:]))


SLASH = """<Target Name="QaSlash" BeforeTargets="ApiLitePreCompile" Condition="'$(OS)' == 'Windows_NT'">
    <PropertyGroup><_ApiLiteGenDir>$(_ApiLiteGenDir)\\</_ApiLiteGenDir></PropertyGroup>
  </Target>"""


def windows_base():
    for label, version_used in (("base", BASE), ("head", HEAD)):
        folder = host("windows-plain-" + label, {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)},
                      version=version_used, sdk="Microsoft.NET.Sdk")
        run = build(folder, "P")
        describe("windows-unchanged-targets", label + " P", run, show=4)


def windows_slash():
    newer = peer("QaNewerWin", emitting(constant(3)), roslyn="4.14.0")
    for name, case in {
        "framework": dict(files={"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}),
        "rdg-stj": dict(files={"Host.cs": FRAMEWORK_HOST},
                        props="<ApiLiteJson>stj</ApiLiteJson><PublishAot>true</PublishAot>"),
        "peer": dict(files={"Host.cs": LIMIT_HOST}, sdk="Microsoft.NET.Sdk", peers=[newer]),
        "interceptors": dict(files={"Host.cs": FRAMEWORK_HOST}, props=INTERCEPTORS),
    }.items():
        probe = "windows-slash-" + name
        folder = host(probe, targets=SLASH, **case)
        runs = {mode: build(folder, mode) for mode in ("M", "O", "P")}
        for mode, run in runs.items():
            describe(probe, mode, run, show=10)
            if run["exit"] != 0:
                say("\n".join(run["output"].splitlines()[-15:]))
        compare(probe, "O against P", runs["O"], runs["P"], show=6)
        describe(probe, "P, TreatWarningsAsErrors", build(folder, "P", ["-p:TreatWarningsAsErrors=true"]), show=8)


ATTRIBUTE_HOST = """using Neemle.ApiLite;
using Supplied;

namespace Probe;

public sealed partial class Money
{
    public string? Currency { get; set; }
    public long Cents { get; set; }
}

[ApiController("money")]
public sealed class Rows
{
    [Post("add")]
    public Task<Outcome<Money>> Add(Money body) => throw new NotImplementedException();
}
"""

ATTRIBUTE_SUPPLIED = """namespace Probe
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Supplied.MoneyConverter))]
    public sealed partial class Money { }
}
namespace Supplied
{
    public sealed class MoneyConverter : System.Text.Json.Serialization.JsonConverter<Probe.Money>
    {
        public override Probe.Money Read(ref System.Text.Json.Utf8JsonReader reader, System.Type type,
            System.Text.Json.JsonSerializerOptions options) => new();

        public override void Write(System.Text.Json.Utf8JsonWriter writer, Probe.Money value,
            System.Text.Json.JsonSerializerOptions options) => writer.WriteNullValue();
    }
}
"""


def attribute_only():
    dll = peer("QaAttribute", emitting(ATTRIBUTE_SUPPLIED))
    base_folder = host("attribute-base", {"Host.cs": ATTRIBUTE_HOST}, version=BASE, peers=[dll])
    head_folder = host("attribute-head", {"Host.cs": ATTRIBUTE_HOST}, peers=[dll])
    base_m = build(base_folder, "M")
    base_p = build(base_folder, "P")
    head_o = build(head_folder, "O")
    head_p = build(head_folder, "P")
    strict = build(base_folder, "P", ["-p:TreatWarningsAsErrors=true", "-p:MSBuildTreatWarningsAsErrors=true"])
    for label, run in (("base M", base_m), ("base P", base_p), ("base P, warnings as errors", strict),
                       ("head O", head_o), ("head P", head_p)):
        describe("attribute-only", label, run)
    codec = [t for n, t in base_p["files"].items() if n.endswith("JsonCodecs.g.cs")]
    if codec:
        for line in codec[0].splitlines():
            if "Currency" in line or "Cents" in line:
                say("    base P codec: " + line.strip()[:160])


def vogen_codec():
    folder = host("vogen-codec", {"Host.cs": """using Vogen;
""" + HEADER + """[ValueObject<int>]
public readonly partial struct CustomerId;

public sealed record Order(CustomerId Customer, int Count);

[ApiController("orders")]
public sealed class Orders
{
    [Get("find")] public Task<Outcome<Order>> Find(int id) => throw new NotImplementedException();
}
"""}, packages=[("Vogen", "8.0.7")])
    run = build(folder, "O")
    describe("vogen-codec", "O", run)
    for name, text in run["files"].items():
        if name.endswith("JsonCodecs.g.cs"):
            lines = text.splitlines()
            for index, line in enumerate(lines):
                if "CustomerId" in line and ("Write" in line or "static" in line):
                    say("\n".join("    " + x[:170] for x in lines[index:index + 8]))


def console_shared():
    good = peer("QaGood5", emitting(constant(3)))
    noisy = peer("QaNoisy2", running("""Console.WriteLine("StandIn : error SI001: noisy on stdout");"""))
    warner = peer("QaNoisy3", running("""Console.WriteLine("StandIn : warning SI002: noisy on stdout");"""))
    for name, dll in (("error-line", noisy), ("warning-line", warner)):
        folder = host("console-" + name, {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}, peers=[dll])
        describe("console-" + name, "M with the compiler server", build(folder, "M", shared=True))
        describe("console-" + name, "O with the compiler server", build(folder, "O", shared=True))
        describe("console-" + name, "P with the compiler server", build(folder, "P", shared=True))


def dependencies_listed():
    peers, libs = [], []
    for name, ref in (("QaDepA", "Shared1.0.0/bin/Release/netstandard2.0/Shared.dll"),
                      ("QaDepB", "Shared2.0.0/bin/Release/netstandard2.0/Shared.dll"),
                      ("QaDepC", "Neemle.CSharpComposer9.0.0/bin/Release/netstandard2.0/Neemle.CSharpComposer.dll")):
        folder = os.path.join(WORK, "peers", name, "bin", "Release", "netstandard2.0")
        dll = os.path.join(folder, name + ".dll")
        lib = os.path.join(folder, os.path.basename(ref))
        if not (os.path.exists(dll) and os.path.exists(lib)):
            result("deps-listed", f"missing {dll} or {lib}")
            return
        peers.append(dll)
        libs.append(lib)
    host_source = """using Neemle.ApiLite;
using Supplied;

namespace Probe;

[ApiController("deps")]
public sealed class Rows
{
    [Get("find")]
    public Task<Outcome<int>> Find(
        [ApiParam("a", MaxLength = A.N)] string a, [ApiParam("b", MaxLength = B.N)] string b,
        [ApiParam("c", MaxLength = C.N)] string c) => throw new NotImplementedException();
}
"""
    supplied = "".join(f"namespace Supplied {{ public static class {m} {{ public const int N = {v}; }} }}\n"
                       for m, v in (("A", 3), ("B", 4), ("C", 5)))
    twin = build(host("depsl-twin", {"Host.cs": host_source, "Supplied.cs": supplied}), "P")
    folder = host("depsl-read", {"Host.cs": host_source}, peers=peers + libs)
    for mode in ("M", "P"):
        run = build(folder, mode)
        describe("deps-listed", mode, run)
        if mode == "P":
            compare("deps-listed", "private dependencies listed as analyzers: P against twin", twin, run)


# ---------------------------------------------------------------------------------------------------------------------
# Realistic checks: popular generators, base against head

def against_base(probe, files, packages):
    base_folder = host(probe + "-base", files, version=BASE, packages=packages)
    head_folder = host(probe + "-head", files, packages=packages)
    runs = {"base M": build(base_folder, "M"), "base P": build(base_folder, "P"),
            "head O": build(head_folder, "O"), "head P": build(head_folder, "P")}
    for label, run in runs.items():
        describe(probe, label, run)
    compare(probe, "base P against head P", runs["base P"], runs["head P"], show=6)
    return runs


def thinktecture():
    packages = [("Thinktecture.Runtime.Extensions.Json", "10.6.0")]
    types = """using Thinktecture;
""" + HEADER + """[ComplexValueObject]
public partial class Boundary
{
    public decimal Lower { get; }
    public decimal Upper { get; }
}

public sealed record Span(string Name, Boundary Limits);

"""
    runs = against_base("thinktecture-response", {"Host.cs": types + """[ApiController("spans")]
public sealed class Rows
{
    [Get("find")] public Task<Outcome<Span>> Find(int id) => throw new NotImplementedException();
}
"""}, packages)
    for name, text in runs["base P"]["files"].items():
        if name.endswith("JsonCodecs.g.cs"):
            for line in text.splitlines():
                if "Lower" in line or "Upper" in line:
                    say("    base P codec: " + line.strip()[:160])
    against_base("thinktecture-request", {"Host.cs": types + """[ApiController("spans")]
public sealed class Rows
{
    [Post("add")] public Task<Outcome<int>> Add(Span body) => throw new NotImplementedException();
}
"""}, packages)


def id_parameter():
    against_base("stronglytypedid-parameter", {"Host.cs": """using StronglyTypedIds;
""" + HEADER + """[StronglyTypedId]
public readonly partial struct TicketId;

[ApiController("tickets")]
public sealed class Tickets
{
    [Get("{id}")] public Task<Outcome<int>> Find(TicketId id) => throw new NotImplementedException();
}
"""}, [("StronglyTypedId", "1.0.0-beta08")])
    against_base("vogen-parameter", {"Host.cs": """using Vogen;
""" + HEADER + """[ValueObject<int>]
public readonly partial struct CustomerId;

[ApiController("customers")]
public sealed class Customers
{
    [Get("{id}")] public Task<Outcome<int>> Find(CustomerId id) => throw new NotImplementedException();
}
"""}, [("Vogen", "8.0.7")])


# ---------------------------------------------------------------------------------------------------------------------
# Delta: cd06d8ce. Sources with a byte order mark, UTF-16 and non-ASCII text; Windows with the unchanged targets.

CYRILLIC = """using Neemle.ApiLite;
using Neemle.ApiLite.Validation;
using Supplied;

namespace Probe;

public sealed record Note([property: MaxLength(5)] string Назва, string Text = "за замовчуванням");

[ApiController("notes")]
public sealed class Rows
{
    [Get("find")]
    public Task<Outcome<Note>> Find([ApiParam("пошук — «лапки»", MaxLength = Texts.N)] string q) =>
        throw new NotImplementedException();

    [Post("add")]
    public Task<Outcome<Note>> Add(Note body) => throw new NotImplementedException();
}
"""


def encoded(name, version=HEAD):
    folder = host(name, {"Host.cs": CYRILLIC, "Supplied.cs": constant(3)}, version=version)
    for file, encoding in (("Host.cs", "utf-8-sig"), ("Supplied.cs", "utf-16")):
        with open(os.path.join(folder, file), "w", encoding=encoding, newline="\r\n") as handle:
            handle.write(CYRILLIC if file == "Host.cs" else constant(3))
    return folder


def bom():
    base = encoded("bom-base", BASE)
    head = encoded("bom-head")
    runs = {"base M": build(base, "M"), "base P": build(base, "P"), "head M": build(head, "M"),
            "head O": build(head, "O"), "head P": build(head, "P")}
    for label, run in runs.items():
        describe("bom", label, run)
    compare("bom", "default mode, base against head", runs["base M"], runs["head M"])
    compare("bom", "pre-compile, base against head reading off", runs["base P"], runs["head O"])
    compare("bom", "head, default mode against pre-compile", runs["head M"], runs["head P"])


def probed(folder):
    return [line.split("=", 1)[1] for line in options_text(folder).splitlines()
            if line.startswith("ApiLiteRunnerProbe=")]


def stamps(folder, sub="obj"):
    found = {}
    for current, _, names in os.walk(os.path.join(folder, sub)):
        if "Neemle.ApiLite.Generator" in current.replace("\\", "/").split("/"):
            for name in names:
                found[os.path.join(current, name)] = os.path.getmtime(os.path.join(current, name))
    return found


def strict_run(probe, folder):
    run = build(folder, "P", ["-p:TreatWarningsAsErrors=true", "-p:MSBuildTreatWarningsAsErrors=true"])
    describe(probe, "P, every warning an error", run, show=8)


def windows_delta():
    say("work folder: " + WORK + "   NuGet cache: " + os.environ.get("NUGET_PACKAGES", ""))
    base = host("plain-base", {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}, version=BASE,
                sdk="Microsoft.NET.Sdk")
    describe("win-plain", "base P (unchanged targets)", build(base, "P"), show=3)
    newer = peer("QaNewerWin", emitting(constant(3)), roslyn="4.14.0")
    cases = {
        "plain": dict(files={"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}, sdk="Microsoft.NET.Sdk"),
        "framework": dict(files={"Host.cs": FRAMEWORK_HOST, "View.razor": VIEW}),
        "stj-aot": dict(files={"Host.cs": FRAMEWORK_HOST},
                        props="<ApiLiteJson>stj</ApiLiteJson><PublishAot>true</PublishAot>"),
        "demo": dict(files=demo_files("demo"),
                     props="<PublishAot>true</PublishAot><RootNamespace>ApiLiteDemo</RootNamespace>"
                           "<OutputType>Exe</OutputType><AssemblyName>ApiLiteDemo</AssemblyName>"),
    }
    for name, case in cases.items():
        probe = "win-" + name
        folder = host(probe, **case)
        runs = {mode: build(folder, mode) for mode in ("M", "O", "P")}
        for mode, run in runs.items():
            describe(probe, mode, run, show=6)
        compare(probe, "M against P", runs["M"], runs["P"], show=4)
        compare(probe, "O against P", runs["O"], runs["P"], show=4)
        say("    probes: " + " | ".join(probed(folder)[:2]))
        strict_run(probe, folder)

    twin = build(host("win-peer-twin", {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)},
                      sdk="Microsoft.NET.Sdk"), "P")
    folder = host("win-peer", {"Host.cs": LIMIT_HOST}, sdk="Microsoft.NET.Sdk", peers=[newer])
    read = build(folder, "P")
    describe("win-peer", "newer-compiler peer, P", read)
    compare("win-peer", "newer-compiler peer: P against twin", twin, read)
    say("    probes: " + " | ".join(probed(folder)[:2]))
    before = stamps(folder)
    again = build(folder, "P", clean=False)
    after = stamps(folder)
    describe("win-peer", "built again, nothing changed", again)
    result("win-peer", f"runner files before {len(before)}, after {len(after)}, rewritten or removed "
                       f"{sum(1 for k, v in before.items() if after.get(k) != v)}")
    strict_run("win-peer", folder)

    for label, value in (("plain", "obj\\pregen"), ("slash", "obj\\pre gen\\")):
        probe = "win-outpath-" + label
        folder = host(probe, {"Host.cs": LIMIT_HOST, "Supplied.cs": constant(3)}, sdk="Microsoft.NET.Sdk",
                      props=f"<ApiLitePreCompileOutputPath>{value}</ApiLitePreCompileOutputPath>")
        first = build(folder, "P")
        out = os.path.join(folder, *value.strip("\\").split("\\"))
        count = sum(len(names) for _, _, names in os.walk(out))
        second = build(folder, "P", clean=False)
        describe(probe, "first build", first)
        describe(probe, "second build", second)
        result(probe, f"runner files under {value}: {count}, after the second build "
                      f"{sum(len(names) for _, _, names in os.walk(out))}")

    head = encoded("win-bom")
    runs = {mode: build(head, mode) for mode in ("M", "P")}
    for mode, run in runs.items():
        describe("win-bom", mode, run)
    compare("win-bom", "BOM, UTF-16 and Cyrillic: M against P", runs["M"], runs["P"])


def ansi():
    # A legacy source file in the Windows-1251 code page, no byte order mark: comments and a description in Cyrillic.
    text = "// коментар у старій кодировці\n" + CYRILLIC
    text = text.replace("Назва", "Name").replace("«лапки»", "лапки").replace("—", "-")

    def make(name, version=HEAD):
        folder = host(name, {"Host.cs": "x", "Supplied.cs": constant(3)}, version=version)
        with open(os.path.join(folder, "Host.cs"), "wb") as handle:
            handle.write(text.encode("cp1251"))
        return folder

    base, head = make("ansi-base", BASE), make("ansi-head")
    runs = {"base M": build(base, "M"), "base P": build(base, "P"), "head O": build(head, "O"),
            "head P": build(head, "P")}
    for label, run in runs.items():
        describe("ansi", label, run)
    compare("ansi", "Windows-1251 source: base P against head P", runs["base P"], runs["head P"])


GROUPS = {
    "peers": [sites, encoding, optimization, version, cancelled, console, once, never, broken, dependencies, dependencies_listed],
    "real": [mvvm, vogen, strongly, mapperly, mediator, refit, enums, memorypack, autoconstructor, options, linq],
    "identity": [identity, stj_aot, no_bincore],
    "sdk11": [newer_sdk],
    "windows": [windows],
    "followup": [signing, interceptors, attribute_only, vogen_codec, console_shared],
    "windows2": [windows_base, windows_slash],
    "realistic": [thinktecture, id_parameter],
    "delta": [sites, encoding, broken, never, bom, identity, stj_aot, no_bincore, mvvm, mapperly, mediator,
              refit, enums, memorypack, autoconstructor, options, linq],
    "windelta": [windows_delta],
    "ansi": [ansi],
    "final": [sites, encoding, optimization, attribute_only, console_shared, signing, never, broken, identity, stj_aot],
}


def main():
    os.makedirs(os.path.join(WORK, "hosts"), exist_ok=True)
    group = sys.argv[1]
    if group != "sdk11":
        write(os.path.join(WORK, "hosts", "global.json"),
              '{"sdk":{"version":"10.0.100","rollForward":"latestFeature","allowPrerelease":false}}')
    for probe in GROUPS[group]:
        say(f"\n==================== {probe.__name__} ====================")
        try:
            probe()
        except Exception:  # a probe that breaks is reported and the next one runs
            result(probe.__name__, "PROBE ERROR")
            say(traceback.format_exc())
    say("\n==================== SUMMARY ====================")
    for line in SUMMARY:
        say(line)


main()
