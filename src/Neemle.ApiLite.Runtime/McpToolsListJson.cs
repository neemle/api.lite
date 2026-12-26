using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

public static class McpToolsListJson
{
    public static string Render(
        IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, string> outputSchemas)
    {
        var sb = new StringBuilder("{\"tools\":[");
        for (var i = 0; i < tools.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var (name, desc, args) = tools[i];
            sb.Append($"{{\"name\":\"{McpWire.J(name)}\",\"description\":\"{McpWire.J(desc)}\",\"inputSchema\":{{\"type\":\"object\"");
            if (args.Count > 0)
            {
                sb.Append(",\"properties\":{");
                for (var j = 0; j < args.Count; j++)
                {
                    if (j > 0) sb.Append(',');
                    sb.Append($"\"{McpWire.J(args[j].Name)}\":{{");
                    if (args[j].Schema is { Length: > 0 } node)
                        sb.Append(node);
                    else if (args[j].Type == McpArgumentValidation.TypeAny)
                    {
                        if (args[j].Hint is { } any) sb.Append($"\"description\":\"{McpWire.J(any)}\"");
                    }
                    else
                    {
                        sb.Append($"\"type\":\"{McpWire.J(args[j].Type)}\"");
                        if (args[j].Hint is { } h) sb.Append($",\"description\":\"{McpWire.J(h)}\"");
                    }
                    sb.Append('}');
                }
                sb.Append('}');
                var req = args.Where(x => x.Required || x.RequiredByTool).Select(x => $"\"{McpWire.J(x.Name)}\"").ToArray();
                if (req.Length > 0) sb.Append($",\"required\":[{string.Join(',', req)}]");
            }
            sb.Append('}');
            if (outputSchemas.TryGetValue(name, out var schema))
            {
                using var probe = JsonDocument.Parse(schema);
                sb.Append(",\"outputSchema\":").Append(schema);
            }
            sb.Append('}');
        }
        sb.Append("]}");
        return sb.ToString();
    }
}
