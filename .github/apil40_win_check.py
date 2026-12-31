"""Throwaway (APIL-40): pre-compile on Windows with dotnet build and Visual Studio MSBuild. Never merged.

FEED holds the packed package. Each case is a small host built with ApiLitePreCompile=true; a case passes when the
build succeeds, no PRECOMPILE diagnostic is printed and the runner's files hold the limit the host states. The peer is
built for a compiler newer than the package's and supplies that limit.
"""
import glob
import os
import subprocess
import sys

FEED = os.path.abspath(os.environ["FEED"])
WORK = os.path.join(os.environ["RUNNER_TEMP"], "apil40 probe")
VERSION = os.path.basename(glob.glob(os.path.join(FEED, "Neemle.ApiLite.*.nupkg"))[0])[len("Neemle.ApiLite."):-6]
FAILED = []

CONSTANT = "namespace Supplied { public static class Texts { public const int N = 31; } }"
HOST = """using Neemle.ApiLite;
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


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def nuget_config(folder):
    write(os.path.join(folder, "nuget.config"),
          '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear />'
          f'<add key="local" value="{FEED}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" />'
          '</packageSources><packageSourceMapping><packageSource key="local"><package pattern="Neemle.ApiLite" />'
          '</packageSource><packageSource key="nuget.org"><package pattern="*" /></packageSource>'
          '</packageSourceMapping></configuration>')


def run(command, folder):
    done = subprocess.run(command, cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=600)
    return done.returncode, done.stdout + done.stderr


def peer():
    folder = os.path.join(WORK, "peer")
    write(os.path.join(folder, "Peer.csproj"), """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <IsRoslynComponent>true</IsRoslynComponent>
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.14.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
""")
    write(os.path.join(folder, "Generator.cs"), """using Microsoft.CodeAnalysis;

[Generator]
public sealed class StandInGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) =>
            spc.AddSource("Peer.g.cs", \"""" + CONSTANT + """\"));
}
""")
    nuget_config(folder)
    code, output = run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo", "-nodeReuse:false"], folder)
    assert code == 0, output
    return os.path.join(folder, "bin", "Release", "netstandard2.0", "Peer.dll")


def host(name, peer_dll=None, props=""):
    folder = os.path.join(WORK, "hosts", name)
    analyzer = f'<Analyzer Include="{peer_dll}" />' if peer_dll else ""
    write(os.path.join(folder, "Host.csproj"), f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
    <ApiLitePreCompile>true</ApiLitePreCompile>
    {props}
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <PackageReference Include="Neemle.ApiLite" Version="{VERSION}" />
    {analyzer}
  </ItemGroup>
</Project>
""")
    write(os.path.join(folder, "Host.cs"), HOST)
    if not peer_dll:
        write(os.path.join(folder, "Supplied.cs"), CONSTANT)
    nuget_config(folder)
    return folder


def check(name, command, folder, generated):
    code, output = run(command, folder)
    precompile = sorted({line.strip()[:400] for line in output.splitlines() if "PRECOMPILE0" in line})
    files = glob.glob(os.path.join(folder, generated, "**", "*.cs"), recursive=True)
    text = "".join(open(f, encoding="utf-8-sig").read() for f in files)
    passed = code == 0 and not precompile and "> 31" in text
    print(f"RESULT {name}: {'PASS' if passed else 'FAIL'}: exit {code}, {len(files)} file(s), "
          f"limit {'found' if '> 31' in text else 'absent'}, {len(precompile)} PRECOMPILE line(s)", flush=True)
    for line in precompile[:12]:
        print("    " + line)
    if code != 0 and not precompile:
        print("\n".join(output.splitlines()[-25:]))
    if not passed:
        FAILED.append(name)


def main():
    vswhere = os.path.join(os.environ["ProgramFiles(x86)"], "Microsoft Visual Studio", "Installer", "vswhere.exe")
    _, found = run([vswhere, "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild",
                    "-find", r"MSBuild\**\Bin\MSBuild.exe"], ".")
    msbuild = found.splitlines()[0].strip()
    print(run([msbuild, "-version", "-nologo"], ".")[1].strip(), "|", msbuild)
    peer_dll = peer()
    common = ["-p:Configuration=Release", "-v:m", "-nologo", "-nodeReuse:false", "-p:UseSharedCompilation=false"]
    pin = os.path.join(WORK, "global.json")
    for sdk in ("10.0.100", None):
        if sdk:
            write(pin, '{"sdk":{"version":"' + sdk + '","rollForward":"latestFeature"}}')
        elif os.path.exists(pin):
            os.remove(pin)
        label = "sdk10" if sdk else "latest"
        properties = host(f"{label}-vs-properties")
        print(label, "SDK", run(["dotnet", "--version"], properties)[1].strip())
        run([msbuild, "Host.csproj", "-restore", "-t:Restore", "-nologo"], properties)
        print(run([msbuild, "Host.csproj", "-nologo", "-p:Configuration=Release",
                   "-getProperty:RoslynTargetsPath,MicrosoftNETBuildTasksDirectoryRoot,NETCoreSdkVersion"],
                  properties)[1])
        target = "net10.0"
        generated = os.path.join("obj", "Release", target, "generated", "Neemle.ApiLite.Generator")
        for tool, command in (("cli", ["dotnet", "build"]), ("vs", [msbuild, "Host.csproj", "-restore"])):
            name = f"{label}-{tool}"
            check(f"{name}-plain", [*command, *common], host(f"{name}-plain"), generated)
            check(f"{name}-peer", [*command, *common], host(f"{name}-peer", peer_dll), generated)
            moved = host(f"{name}-output-path", props="<ApiLitePreCompileOutputPath>$(MSBuildProjectDirectory)/gen out"
                         "</ApiLitePreCompileOutputPath>")
            check(f"{name}-output-path", [*command, *common], moved, "gen out")
    print("FAILED: " + (", ".join(FAILED) or "none"))
    sys.exit(1 if FAILED else 0)


main()
