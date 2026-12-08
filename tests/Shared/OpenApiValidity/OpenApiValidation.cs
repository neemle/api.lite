using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public sealed class OpenApiValidation
{
    private readonly JsonElement root;

    internal OpenApiValidation(JsonElement root, IReadOnlyList<OpenApiFinding> findings)
    {
        this.root = root;
        Findings = findings;
    }

    public IReadOnlyList<OpenApiFinding> Findings { get; }

    public bool IsValid => Findings.Count == 0;

    public IReadOnlyList<string> Errors => [.. Findings.Select(f => f.ToString())];

    public IReadOnlyList<OpenApiSecurityRequirement> SecurityOf(string method, string path)
    {
        if (!OpenApiJson.TryObject(root, "paths", out var paths)
            || !OpenApiJson.TryObject(paths, path, out var item)
            || !OpenApiJson.TryObject(item, method, out var operation))
            throw new KeyNotFoundException("the document has no operation " + method + " " + path);
        if (OpenApiJson.TryMember(operation, "security", out var own)) return OpenApiSecurityReader.Read(own);
        return OpenApiJson.TryMember(root, "security", out var inherited) ? OpenApiSecurityReader.Read(inherited) : [];
    }
}
