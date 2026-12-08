using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiSchemeCheck
{
    private static readonly string[] KeyLocations = ["query", "header", "cookie"];

    private static readonly Dictionary<string, string[]> FlowUrls = new(StringComparer.Ordinal)
    {
        ["implicit"] = ["authorizationUrl"],
        ["password"] = ["tokenUrl"],
        ["clientCredentials"] = ["tokenUrl"],
        ["authorizationCode"] = ["authorizationUrl", "tokenUrl"],
    };

    public static void Run(JsonElement root, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryObject(root, "components", out var components)
            || !OpenApiJson.TryObject(components, "securitySchemes", out var schemes))
            return;
        var path = OpenApiJsonPath.Member(
            OpenApiJsonPath.Member(OpenApiJsonPath.Root, "components"), "securitySchemes");
        foreach (var scheme in schemes.EnumerateObject().Where(s => !OpenApiJson.IsReference(s.Value)))
            One(scheme.Value, OpenApiJsonPath.Member(path, scheme.Name), findings);
    }

    private static void One(JsonElement scheme, string path, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryText(scheme, "type", out var type))
        {
            findings.Add(new(OpenApiRules.SchemeField, path, "a security scheme requires a type"));
            return;
        }
        switch (type)
        {
            case "http": Need(scheme, "scheme", type, path, findings); break;
            case "apiKey": ApiKey(scheme, path, findings); break;
            case "oauth2": Flows(scheme, path, findings); break;
            case "openIdConnect": Need(scheme, "openIdConnectUrl", type, path, findings); break;
            default:
                findings.Add(new(OpenApiRules.SchemeField, path,
                    "type '" + type + "' is none of apiKey, http, oauth2, openIdConnect"));
                break;
        }
    }

    private static void Need(JsonElement owner, string field, string type, string path, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryText(owner, field, out _))
            findings.Add(new(OpenApiRules.SchemeField, path, "a '" + type + "' scheme requires '" + field + "'"));
    }

    private static void ApiKey(JsonElement scheme, string path, List<OpenApiFinding> findings)
    {
        Need(scheme, "name", "apiKey", path, findings);
        if (!OpenApiJson.TryText(scheme, "in", out var location))
            findings.Add(new(OpenApiRules.SchemeField, path, "an 'apiKey' scheme requires 'in'"));
        else if (!KeyLocations.Contains(location))
            findings.Add(new(OpenApiRules.SchemeField, path,
                "'in' must be query, header or cookie, found '" + location + "'"));
    }

    private static void Flows(JsonElement scheme, string path, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryObject(scheme, "flows", out var flows))
        {
            findings.Add(new(OpenApiRules.SchemeField, path, "an 'oauth2' scheme requires 'flows'"));
            return;
        }
        var flowsPath = OpenApiJsonPath.Member(path, "flows");
        foreach (var flow in flows.EnumerateObject().Where(f => FlowUrls.ContainsKey(f.Name)))
            Flow(flow, OpenApiJsonPath.Member(flowsPath, flow.Name), findings);
    }

    private static void Flow(JsonProperty flow, string path, List<OpenApiFinding> findings)
    {
        if (flow.Value.ValueKind != JsonValueKind.Object)
        {
            findings.Add(new(OpenApiRules.FlowField, path, "an OAuth flow must be an object"));
            return;
        }
        foreach (var url in FlowUrls[flow.Name])
            if (!OpenApiJson.TryText(flow.Value, url, out _))
                findings.Add(new(OpenApiRules.FlowField, path, "the '" + flow.Name + "' flow requires '" + url + "'"));
        if (!OpenApiJson.TryObject(flow.Value, "scopes", out _))
            findings.Add(new(OpenApiRules.FlowField, path,
                "the '" + flow.Name + "' flow requires 'scopes' (it may be empty)"));
    }
}
