using System.Text.Json;

namespace Neemle.Api.Lite;

public sealed class FieldObjectValue : IEquatable<FieldObjectValue>
{
    public FieldObjectValue(IEnumerable<KeyValuePair<string, object?>> members)
    {
        var sorted = new List<KeyValuePair<string, object>>();
        foreach (var (name, value) in members)
        {
            if (value is not (string or double or bool))
                throw new ArgumentException("an object member is a string, a number or a boolean", nameof(members));
            sorted.Add(new KeyValuePair<string, object>(name, value!));
        }

        sorted.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        for (var i = 1; i < sorted.Count; i++)
            if (string.Equals(sorted[i - 1].Key, sorted[i].Key, StringComparison.Ordinal))
                throw new ArgumentException("an object member name appears once", nameof(members));

        Members = sorted;
    }

    public IReadOnlyList<KeyValuePair<string, object>> Members { get; }

    public static bool TryBind(JsonElement element, out FieldObjectValue? value, out string? why)
    {
        value = null;
        why = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            why = "the value is not a JSON object";
            return false;
        }

        var bound = new List<KeyValuePair<string, object?>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in element.EnumerateObject())
        {
            var quoted = "\"" + McpWire.J(member.Name) + "\"";
            if (!seen.Add(member.Name))
            {
                why = $"member {quoted} appears more than once";
                return false;
            }

            switch (member.Value.ValueKind)
            {
                case JsonValueKind.String: bound.Add(new(member.Name, member.Value.GetString())); break;
                case JsonValueKind.True: bound.Add(new(member.Name, true)); break;
                case JsonValueKind.False: bound.Add(new(member.Name, false)); break;
                case JsonValueKind.Number:
                    if (!McpArgumentValidation.Representable(member.Value))
                    {
                        why = $"member {quoted} is a JSON number outside the range this server can represent";
                        return false;
                    }
                    bound.Add(new(member.Name, member.Value.GetDouble()));
                    break;
                default:
                    why = $"member {quoted} is "
                        + McpArgumentValidation.Article(McpArgs.WireKind(member.Value.ValueKind)) + " "
                        + McpArgs.WireKind(member.Value.ValueKind)
                        + ", and an object member must be a string, a number or a boolean";
                    return false;
            }
        }

        value = new FieldObjectValue(bound);
        return true;
    }

    public static void Write(Utf8JsonWriter writer, FieldObjectValue value)
    {
        writer.WriteStartObject();
        foreach (var (name, member) in value.Members)
        {
            writer.WritePropertyName(name);
            switch (member)
            {
                case string text: writer.WriteStringValue(text); break;
                case bool flag: writer.WriteBooleanValue(flag); break;
                case double number: writer.WriteNumberValue(number); break;
            }
        }
        writer.WriteEndObject();
    }

    public bool Equals(FieldObjectValue? other)
    {
        if (other is null || other.Members.Count != Members.Count) return false;
        for (var i = 0; i < Members.Count; i++)
            if (!string.Equals(Members[i].Key, other.Members[i].Key, StringComparison.Ordinal)
                || !Members[i].Value.Equals(other.Members[i].Value))
                return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is FieldObjectValue other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (name, member) in Members)
        {
            hash.Add(name, StringComparer.Ordinal);
            hash.Add(member);
        }
        return hash.ToHashCode();
    }
}
