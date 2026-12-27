using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite;

// The info of the document and the OpenAPI version it states.
public sealed record OpenApiInfo(string Title, string Version, string OpenApi = "3.0.3");

// A security scheme of the document's components, e.g. new("bearer", "http", "bearer").
public sealed record OpenApiSecurityScheme(string Name, string Type, string Scheme)
{
    public OpenApiSecurityScheme(string name, OpenApiSecuritySchemeObject definition) : this(name, "", "")
    {
        ArgumentNullException.ThrowIfNull(definition);
        Definition = definition;
    }

    public OpenApiSecuritySchemeObject? Definition { get; }
}

// Where a configured-map container sits: the property Container of the component schema Schema. The generator
// publishes one per container as an entry of the assembly's ConfiguredMaps fragment.
public sealed record ConfiguredMapPoint(string Schema, string Container);

// One key of a configured map: its schema members (a JSON object's members without the braces, e.g.
// "type":"string","enum":["a","b"], written verbatim as an [McpSchemaFragment] is), its description and whether a
// value must carry it.
public sealed record ConfiguredMapKey(string Name, string SchemaMembers, string Description, bool Required);

// One shape a configured map can take, titled: the keys legal in it.
public sealed record ConfiguredMapVariant(string Title, IReadOnlyList<ConfiguredMapKey> Keys);

// What a container is expanded to: a description and one anyOf branch per variant (no variant: an empty properties
// object, which matches any object).
public sealed record ConfiguredMapExpansion(string Description, IReadOnlyList<ConfiguredMapVariant> Variants);

// The OpenAPI document built from the fragments the generator publishes per assembly (Paths, Schemas,
// ConfiguredMaps). MapApiLite serves the document of every registered assembly unexpanded; an application serving one
// of its own (expanded per caller, or stating security schemes) builds it with these members.
public static class OpenApiDocument
{
    /// <summary>
    /// The document of the given paths and schemas, stating <paramref name="securitySchemes"/>. An operation that needs
    /// a caller lists them all as alternatives; one restricted to a list, such as "r,m", lists the names of its list, and
    /// <paramref name="securitySchemes"/> must then hold a scheme for every listed name.
    /// </summary>
    /// <exception cref="ArgumentException">A listed name has no scheme, or a scheme lacks its definition.</exception>
    public static string Compose(
        OpenApiInfo info, string paths, string schemas, IReadOnlyList<OpenApiSecurityScheme> securitySchemes)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(securitySchemes);
        var schemes = string.Join(",", securitySchemes.Select(s => Q(s.Name) + ":" + Component(s)));
        var requirements = RestSecurityJson.Requirements(securitySchemes.Select(s => (s.Name, "[]")));
        return "{\"openapi\":" + Q(info.OpenApi) + ",\"info\":{\"title\":" + Q(info.Title) + ",\"version\":" + Q(info.Version) + "},"
            + "\"paths\":{" + SecuritySubstitution.Replace(paths, list => list is null ? requirements : Listed(list, securitySchemes)) + "},"
            + "\"components\":{\"securitySchemes\":{" + schemes + "},"
            + "\"schemas\":{" + Written(info.OpenApi, schemas) + "}}}";
    }

    // The generator writes an exclusive bound as OpenAPI 3.0 states it, a flag beside the bound. 3.1 takes the bound
    // itself under the exclusive keyword. A quote inside a JSON string is escaped, so the pair matched here is only
    // ever a pair of members.
    private static readonly Regex ExclusiveMinimum =
        new("\"minimum\":([-+.0-9E]+),\"exclusiveMinimum\":true", RegexOptions.CultureInvariant);

    private static readonly Regex ExclusiveMaximum =
        new("\"maximum\":([-+.0-9E]+),\"exclusiveMaximum\":true", RegexOptions.CultureInvariant);

    private static string Written(string version, string schemas) =>
        version.StartsWith("3.1", StringComparison.Ordinal)
            ? ExclusiveMaximum.Replace(
                ExclusiveMinimum.Replace(schemas, "\"exclusiveMinimum\":$1"), "\"exclusiveMaximum\":$1")
            : schemas;

    // An action restricted with [Authorize(Scheme = ...)]: one requirement per name it declared, each of them a scheme
    // the document was given, so the document never names one it does not declare.
    private static string Listed(string list, IReadOnlyList<OpenApiSecurityScheme> securitySchemes)
    {
        var names = SchemeList.Names(list);
        if (names.FirstOrDefault(n => securitySchemes.All(s => s.Name != n)) is { } unknown)
            throw new ArgumentException(
                $"An action allows the security scheme '{unknown}' and the document was given no scheme of that name.",
                nameof(securitySchemes));
        return RestSecurityJson.Requirements(names.Select(n => (n, "[]")));
    }

    private static string Component(OpenApiSecurityScheme scheme)
    {
        if (scheme.Definition is { } definition) return RestSecurityJson.Scheme(definition);
        if (scheme.Type is "apiKey" or "oauth2" or "openIdConnect")
            throw new ArgumentException(
                $"The security scheme '{scheme.Name}' of type {scheme.Type} needs its definition: build it as "
                + "new OpenApiSecurityScheme(name, OpenApiSecuritySchemeObject).", nameof(scheme));
        return "{\"type\":" + Q(scheme.Type) + ",\"scheme\":" + Q(scheme.Scheme) + "}";
    }

    public static string Merge(IReadOnlyList<string> fragments)
    {
        var joined = Joined(fragments);
        return fragments.Count(s => s.Length > 0) < 2 ? joined : PathItemMerge.Join(joined);
    }

    public static IReadOnlyList<ConfiguredMapPoint> ConfiguredMapPoints(IReadOnlyList<string> configuredMapFragments)
    {
        var merged = Joined(configuredMapFragments);
        if (merged.Length == 0) return [];

        var points = new List<ConfiguredMapPoint>();
        using var doc = JsonDocument.Parse("[" + merged + "]");
        foreach (var point in doc.RootElement.EnumerateArray())
            points.Add(new ConfiguredMapPoint(
                point.GetProperty("schema").GetString()!, point.GetProperty("container").GetString()!));
        return points;
    }

    // The schemas fragment with every container at a point expanded. A schema with no container is kept byte for
    // byte; in a schema with one, every member but "properties" is, and every property but the container. The
    // expanded container keeps its unexpanded members except description, properties and anyOf, then states the
    // expansion's description and its variants.
    public static string ExpandConfiguredMaps(
        string schemas, IReadOnlyList<ConfiguredMapPoint> points, ConfiguredMapExpansion expansion)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(expansion);
        if (points.Count == 0) return schemas;

        using var doc = JsonDocument.Parse("{" + schemas + "}");
        var sb = new StringBuilder();
        foreach (var schema in doc.RootElement.EnumerateObject())
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(Q(schema.Name)).Append(':');
            var containers = points.Where(p => p.Schema == schema.Name).Select(p => p.Container).ToList();
            sb.Append(containers.Count == 0 ? schema.Value.GetRawText() : ExpandSchema(schema.Value, containers, expansion));
        }
        return sb.ToString();
    }

    private static string Joined(IReadOnlyList<string> fragments)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        return string.Join(",", fragments.Where(s => s.Length > 0));
    }

    private static string ExpandSchema(JsonElement schema, List<string> containers, ConfiguredMapExpansion expansion)
    {
        var sb = new StringBuilder("{");
        foreach (var member in schema.EnumerateObject())
        {
            if (sb.Length > 1) sb.Append(',');
            sb.Append(Q(member.Name)).Append(':');
            if (member.Name != "properties") { sb.Append(member.Value.GetRawText()); continue; }

            var properties = new StringBuilder("{");
            foreach (var property in member.Value.EnumerateObject())
            {
                if (properties.Length > 1) properties.Append(',');
                properties.Append(Q(property.Name)).Append(':');
                properties.Append(containers.Contains(property.Name)
                    ? Expansion(property.Value, expansion)
                    : property.Value.GetRawText());
            }
            sb.Append(properties.Append('}'));
        }
        return sb.Append('}').ToString();
    }

    private static string Expansion(JsonElement unexpanded, ConfiguredMapExpansion expansion)
    {
        var sb = new StringBuilder("{");
        foreach (var member in unexpanded.EnumerateObject())
        {
            if (member.Name is "description" or "properties" or "anyOf") continue;
            if (sb.Length > 1) sb.Append(',');
            sb.Append(Q(member.Name)).Append(':').Append(member.Value.GetRawText());
        }

        if (sb.Length > 1) sb.Append(',');
        sb.Append("\"description\":").Append(Q(expansion.Description));

        var branches = expansion.Variants.Select(Branch).ToList();
        sb.Append(branches.Count == 0
            ? ",\"properties\":{}"
            : ",\"anyOf\":[" + string.Join(",", branches) + "]");
        return sb.Append('}').ToString();
    }

    private static string Branch(ConfiguredMapVariant variant)
    {
        var properties = variant.Keys.Select(k =>
            Q(k.Name) + ":{" + k.SchemaMembers + ",\"description\":" + Q(k.Description) + "}");
        var required = variant.Keys.Where(k => k.Required).Select(k => Q(k.Name)).ToList();

        var sb = new StringBuilder("{\"title\":").Append(Q(variant.Title))
            .Append(",\"type\":\"object\",\"properties\":{")
            .Append(string.Join(",", properties)).Append('}');
        if (required.Count > 0)
            sb.Append(",\"required\":[").Append(string.Join(",", required)).Append(']');
        return sb.Append('}').ToString();
    }

    private static string Q(string s) => "\"" + McpWire.J(s) + "\"";
}
