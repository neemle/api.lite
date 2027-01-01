using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal sealed record ProtocolContents(
    IReadOnlyList<WireShape.Message> Requests, IReadOnlyList<WireShape.Message> Results,
    IReadOnlyList<WireShape.Enumeration> Enums, IReadOnlyList<ProtocolContents.Field> Fields)
{
    private const string Request = "request";
    private const string Response = "response";

    internal static ProtocolContents Of(ProtocolOperation operation)
    {
        var shape = operation.Shape;
        var parameter = "a parameter of " + operation.Action.Display;
        var fields = operation.Action.Sent.Select(name => new Field(name, parameter, Request)).ToList();
        var requests = new Side(shape.Requests, fields, Request);
        foreach (var body in shape.Bodies) requests.Root(body.Value, new Field(body.Name, parameter, Request));
        var results = new Side(shape.Results, fields, Response);
        if (shape.Result is { } result)
            results.Root(result, new Field(
                ProtocolNames.ResultField, "the result of " + operation.Action.Display, Response));
        return new ProtocolContents(requests.Reached, results.Reached, [.. shape.Enums.Where(Named)], fields);
    }

    internal static IEnumerable<WireShape.Value> Chain(WireShape.Value value)
    {
        for (var held = value; held is not null; held = held.Element) yield return held;
    }

    internal static string Plain(string id) => id.Replace("global::", "");

    private static bool Named(WireShape.Enumeration one) =>
        !one.Flags && one.Underlying is not (WireShape.Kind.UInt32 or WireShape.Kind.Int64 or WireShape.Kind.UInt64);

    internal sealed record Field(string Name, string Owner, string Message);

    private sealed class Side(EquatableArray<WireShape.Message> messages, List<Field> fields, string side)
    {
        private readonly Dictionary<string, WireShape.Message> reached = new(StringComparer.Ordinal);
        private readonly Queue<WireShape.Message> pending = new();

        internal IReadOnlyList<WireShape.Message> Reached => [.. reached.Values];

        internal void Root(WireShape.Value value, Field field)
        {
            if (value is { Form: WireShape.Form.Object, Nullable: false, ThreeState: WireShape.ThreeState.None })
                Members(messages.First(message => message.Id == value.Type), side);
            else
            {
                fields.Add(field);
                Follow(value);
            }

            while (pending.Count > 0)
            {
                var declared = pending.Dequeue();
                Members(declared, side + " " + declared.Id);
            }
        }

        private void Members(WireShape.Message message, string within)
        {
            foreach (var member in message.Members)
            {
                fields.Add(new Field(member.Name, "a member of " + Plain(message.Id), within));
                Follow(member.Value);
            }
        }

        private void Follow(WireShape.Value value)
        {
            foreach (var held in Chain(value))
                if (held.Form == WireShape.Form.Object && !reached.ContainsKey(held.Type)) Reach(held.Type);
        }

        private void Reach(string id)
        {
            var message = messages.First(one => one.Id == id);
            reached.Add(id, message);
            pending.Enqueue(message);
        }
    }
}
