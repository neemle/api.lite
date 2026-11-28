// Provenance: APIL-8 FULL round 1.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class PackageCleanupRoundOneTests
{
    [Theory]
    [InlineData(".nupkg")]
    [InlineData(".snupkg")]
    public void Cleanup_preserves_foreign_package_with_numeric_id_segment(
        string extension)
    {
        using var fixture = new CleanupFixture();

        var output = Directory.CreateDirectory(
            Path.Combine(fixture.Root, "output")).FullName;

        var own = CreatePackage(output, "Neemle.ApiLite", "1.0.0", extension);
        var foreign = CreatePackage(
            output, "Neemle.ApiLite.2", "3.4.5", extension);

        fixture.Run(output);

        Assert.False(File.Exists(own), "The cleanup target must actually run.");
        Assert.True(File.Exists(foreign), "A foreign package was deleted.");
    }

    [Fact]
    public void Cleanup_noops_when_output_symlink_resolves_to_project_directory()
    {
        using var fixture = new CleanupFixture();

        Directory.CreateSymbolicLink(fixture.Alias, fixture.ProjectDirectory);
        var package = CreatePackage(
            fixture.ProjectDirectory, "Neemle.ApiLite", "1.0.0", ".nupkg");

        fixture.Run(fixture.Alias);

        Assert.True(
            File.Exists(package),
            "The protected project directory was reached through a symlink.");
    }

    private static string CreatePackage(
        string directory, string id, string version, string extension)
    {
        var path = Path.Combine(directory, id + "." + version + extension);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(
            archive.CreateEntry(id + ".nuspec").Open());

        writer.Write(new XElement(
            "package",
            new XElement(
                "metadata",
                new XElement("id", id),
                new XElement("version", version),
                new XElement("authors", "Test"),
                new XElement("description", "Isolated cleanup fixture"))));

        return path;
    }

    private sealed class CleanupFixture : IDisposable
    {
        public string Root { get; } =
            Directory.CreateTempSubdirectory("apil-clean-review-").FullName;

        public string ProjectDirectory { get; }
        public string Alias => Path.Combine(Root, "project-alias");

        public CleanupFixture()
        {
            ProjectDirectory = Directory.CreateDirectory(
                Path.Combine(Root, "project")).FullName;
        }

        public void Run(string output)
        {
            var source = XElement.Load(LibraryTree.Path(
                "src", "Neemle.ApiLite", "Neemle.ApiLite.csproj"));

            var target = source.Elements("Target").Single(
                e => (string?)e.Attribute("Name") ==
                    "ApiLiteCleanPackageOutput");

            var project = Path.Combine(ProjectDirectory, "Cleanup.proj");
            new XElement(
                "Project",
                new XElement(
                    "PropertyGroup",
                    new XElement("PackageId", "Neemle.ApiLite"),
                    new XElement("PackageOutputPath", output)),
                new XElement(target),
                new XElement(
                    "Target", new XAttribute("Name", "GenerateNuspec")))
                .Save(project);

            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = ProjectDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in new[]
            {
                "msbuild", project, "-t:GenerateNuspec",
                "-nologo", "-v:quiet", "-nr:false"
            })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            var exited = process.WaitForExit(30_000);
            if (!exited) process.Kill(entireProcessTree: true);
            Assert.True(exited, "Isolated MSBuild target timed out.");

            var log = stdout.GetAwaiter().GetResult()
                + stderr.GetAwaiter().GetResult();
            Assert.True(process.ExitCode == 0, log);
        }

        public void Dispose()
        {
            if (Directory.Exists(Alias))
                Directory.Delete(Alias);
            Directory.Delete(Root, recursive: true);
        }
    }
}
