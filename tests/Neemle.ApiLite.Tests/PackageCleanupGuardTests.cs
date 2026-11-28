// Provenance: APIL-8 FULL round 1, F4. The pack-output cleanup does nothing when the output folder is this project's
// directory reached through a symbolic link on its path, and it keeps a file it cannot read as this package.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class PackageCleanupGuardTests : IDisposable
{
    // Everything this test writes lives under Root: a stand-in project directory, an output folder, and a link to
    // Root/area (never to anything outside Root).
    private readonly string Root = Directory.CreateTempSubdirectory("apil-clean-guard-").FullName;

    [Fact]
    public void Project_directory_reached_through_a_linked_parent_is_left_alone()
    {
        var project = Directory.CreateDirectory(Path.Combine(Root, "area", "project")).FullName;
        var link = Path.Combine(Root, "area-link");
        Directory.CreateSymbolicLink(link, Path.Combine(Root, "area"));
        var package = Package(project, "Neemle.ApiLite", "1.0.0");

        Run(project, Path.Combine(link, "project"));

        Assert.True(File.Exists(package), "the project directory was cleaned through a link on its path");
    }

    [Fact]
    public void Own_package_is_deleted_and_an_unreadable_file_with_its_name_is_kept()
    {
        var project = Directory.CreateDirectory(Path.Combine(Root, "project")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(Root, "output")).FullName;
        var own = Package(output, "Neemle.ApiLite", "1.0.0");
        var unreadable = Path.Combine(output, "Neemle.ApiLite.1.0.1.nupkg");
        File.WriteAllText(unreadable, "not a zip");

        Run(project, output);

        Assert.False(File.Exists(own), "the cleanup did not run");
        Assert.True(File.Exists(unreadable), "a file that cannot be read as this package was deleted");
        Assert.False(Directory.Exists(Path.Combine(project, "obj", "apilite-package-clean")), "the scratch folder was left behind");
    }

    public void Dispose()
    {
        var link = Path.Combine(Root, "area-link");
        if (File.Exists(link) || Directory.Exists(link)) Directory.Delete(link);
        Directory.Delete(Root, recursive: true);
    }

    private static string Package(string directory, string id, string version)
    {
        var path = Path.Combine(directory, id + "." + version + ".nupkg");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry(id + ".nuspec").Open());
        writer.Write(new XElement("package", new XElement("metadata", new XElement("id", id), new XElement("version", version))));
        return path;
    }

    // Runs the package project's own cleanup target, copied verbatim into a project file in the stand-in directory.
    private static void Run(string projectDirectory, string output)
    {
        var target = XElement.Load(LibraryTree.Path("src", "Neemle.ApiLite", "Neemle.ApiLite.csproj"))
            .Elements("Target").Single(e => (string?)e.Attribute("Name") == "ApiLiteCleanPackageOutput");
        var project = Path.Combine(projectDirectory, "Cleanup.proj");
        new XElement("Project",
                new XElement("PropertyGroup", new XElement("PackageId", "Neemle.ApiLite"), new XElement("PackageOutputPath", output)),
                new XElement(target),
                new XElement("Target", new XAttribute("Name", "GenerateNuspec")))
            .Save(project);

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projectDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "msbuild", project, "-t:GenerateNuspec", "-nologo", "-v:quiet", "-nr:false" })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var exited = process.WaitForExit(30_000);
        if (!exited) process.Kill(entireProcessTree: true);
        Assert.True(exited, "the cleanup target timed out");
        Assert.True(process.ExitCode == 0, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }
}
