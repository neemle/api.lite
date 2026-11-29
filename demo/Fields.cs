// What this file shows
//   Fields an item carries that are defined while the server runs, not in C#. A caller POSTs a field definition to
//   /api/v1/fields ("color" is text, "weight" is a number), and from then on items accept and return a value for it.
//   The C# side declares ONE container for those values: the Fields member of NewItem in Items.cs, marked
//   [McpConfiguredMap]. The generators publish that container in OpenAPI and in the MCP argument schema as an object
//   whose values are scalars, and the generated MCP binding refuses a value that is not one (chapter 8).
//
// What the library leaves to the application
//   Which keys exist and what type each one has. That list lives here, in FieldRegistry, and Check() is where an
//   item's values are held against it: an undeclared key or a value of the wrong type is refused with Outcome.Invalid,
//   which answers 400 on REST and a tool error on MCP, exactly like the other refusals of the demo.

using System.Text.Json;
using Neemle.ApiLite;

// The first sentence the MCP schemas publish for the Fields container. The OpenAPI document keeps the library's
// neutral sentence, because no Neemle.ApiLite.OpenApiMapProse is stated.
[assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.McpMapProse", ApiLiteDemo.FieldProse.Mcp)]

namespace ApiLiteDemo;

static class FieldProse
{
    public const string Mcp = "Fields are defined at run time (C# side: Fields.cs; the keys: the fields.list tool).";
}

// Key is what an item carries the value under; Kind is text, number or flag.
public sealed record FieldDef(string Key, string Kind);

public sealed record FieldList(IReadOnlyList<FieldDef> Fields);

public sealed class FieldRegistry
{
    static readonly string[] Kinds = ["text", "number", "flag"];

    private readonly Dictionary<string, FieldDef> fields = new(StringComparer.Ordinal);
    private readonly Lock gate = new();

    public FieldList All() { lock (gate) return new([.. fields.Values.OrderBy(f => f.Key, StringComparer.Ordinal)]); }

    public Outcome<FieldDef> Define(FieldDef field)
    {
        if (string.IsNullOrEmpty(field.Key) || !field.Key.All(char.IsAsciiLetterOrDigit))
            return Outcome<FieldDef>.Invalid("key must be letters and digits");
        if (!Kinds.Contains(field.Kind)) return Outcome<FieldDef>.Invalid("kind must be one of: " + string.Join(", ", Kinds));
        lock (gate) return fields.TryAdd(field.Key, field) ? Outcome<FieldDef>.Ok(field) : Outcome<FieldDef>.Invalid($"{field.Key} is already defined");
    }

    // REST hands the values over as JsonElement (the body is read by the generated codec); MCP hands them over already
    // bound to string, double, bool or null by the generated argument check. Both end up as the same three types here.
    public string? Check(IReadOnlyDictionary<string, object?>? values, out Dictionary<string, object> kept)
    {
        kept = new(StringComparer.Ordinal);
        if (values is null) return null;
        lock (gate)
        {
            foreach (var (key, raw) in values)
            {
                if (!fields.TryGetValue(key, out var field))
                    return $"fields.{key} is not a defined field; defined: {(fields.Count == 0 ? "none" : string.Join(", ", fields.Keys.Order(StringComparer.Ordinal)))}";
                var value = raw is JsonElement e ? Scalar(e) : raw;
                if (value is null) continue;
                var fits = field.Kind switch { "text" => value is string, "number" => value is double, _ => value is bool };
                if (!fits) return $"fields.{key} must be {field.Kind}";
                kept[key] = value;
            }
        }
        return null;
    }

    static object? Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => e,
    };
}

public static class FieldView
{
    public static string Render(FieldList list) =>
        list.Fields.Count == 0 ? "no fields" : string.Join("\n", list.Fields.Select(f => $"{f.Key}: {f.Kind}"));
}

// Defining a field is REST only; listing them is also an MCP tool, so an MCP caller can learn the keys that the
// argument schema of items.create cannot list (it is generated at build time, before any field exists).
[ApiController("fields")]
public class FieldsController(FieldRegistry registry)
{
    [Post("")]
    public Task<Outcome<FieldDef>> Define(FieldDef body) => Task.FromResult(registry.Define(body));

    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the demo has no tenants")]
    [McpTool("fields.list", Description = "List the fields an item may carry, with the type of each.",
        Mask = "Fields are unavailable", View = typeof(FieldView))]
    [Get("")]
    public Task<Outcome<FieldList>> List() => Task.FromResult(Outcome<FieldList>.Ok(registry.All()));
}

// The OpenAPI document with the Fields container expanded to the keys defined now (chapter 7), served at
// /openapi-fields.json. The generated fragments are kept as they are; OpenApiDocument writes only the container: one
// variant, titled Item, whose keys are the defined fields.
public static class FieldsOpenApi
{
    public const string Path = "/openapi-fields.json";

    public static string Document(FieldRegistry registry)
    {
        var keys = registry.All().Fields
            .Select(f => new ConfiguredMapKey(f.Key, "\"type\":" + Type(f.Kind), $"a {f.Kind} field", false))
            .ToList();
        var schemas = OpenApiDocument.ExpandConfiguredMaps(
            Neemle.ApiLite.Generated.ApiLiteDemoOpenApi.Schemas,
            OpenApiDocument.ConfiguredMapPoints([Neemle.ApiLite.Generated.ApiLiteDemoOpenApi.ConfiguredMaps]),
            new ConfiguredMapExpansion("The fields defined now.", [new ConfiguredMapVariant("Item", keys)]));
        return OpenApiDocument.Compose(
            new OpenApiInfo("api.lite demo", "0.1.0"), Neemle.ApiLite.Generated.ApiLiteDemoOpenApi.Paths, schemas, []);
    }

    static string Type(string kind) => kind switch
    {
        "number" => "\"number\"",
        "flag" => "\"boolean\"",
        _ => "\"string\"",
    };
}
