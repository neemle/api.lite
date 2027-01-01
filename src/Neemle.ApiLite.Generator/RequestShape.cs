using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal sealed record RequestShape(EquatableArray<RequestShape.Field> Fields, EquatableArray<string> Reasons)
{
    internal enum Place { Route, Query, Body }

    internal sealed record Field(string Name, Place Place, string? RestName, Operation.Parameter? Parameter)
    {
        internal WireShape.Member? Member { get; init; }

        internal string? IdType { get; init; }

        internal int? Number { get; init; }
    }

    internal static RequestShape Of(Operation operation, WireShape wire, ModelDeclarations declarations)
    {
        var fields = Gated(operation, declarations)
            .Concat(operation.Parameters.SelectMany(parameter => Sent(parameter, wire)))
            .ToImmutableArray();
        return new RequestShape(fields, [.. Clashes(fields)]);
    }

    private static IEnumerable<Field> Gated(Operation operation, ModelDeclarations declarations)
    {
        if (ModelHooks.Plan(operation.Security, declarations) is not { } plan
            || operation.Parameters.Any(parameter => Takes(parameter, plan.Own.Token)))
            return [];
        return [new Field(plan.Own.Token, Place.Route, plan.Own.Token, null) { IdType = plan.Own.IdType }];
    }

    private static bool Takes(Operation.Parameter parameter, string token) =>
        parameter.Role == ParameterRole.Route
        && string.Equals(parameter.Name, token, System.StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<Field> Sent(Operation.Parameter parameter, WireShape wire) => parameter.Role switch
    {
        ParameterRole.Route => [Text(parameter, Place.Route, wire)],
        ParameterRole.Query => [Text(parameter, Place.Query, wire)],
        ParameterRole.Body => Body(parameter, wire),
        _ => [],
    };

    private static Field Text(Operation.Parameter parameter, Place place, WireShape wire) =>
        new(parameter.Name, place, parameter.Name, parameter)
        {
            Number = wire.Pins.FirstOrDefault(pin => pin.Name == parameter.Name)?.Number,
        };

    private static IEnumerable<Field> Body(Operation.Parameter parameter, WireShape wire)
    {
        var body = wire.Bodies.Single(one => one.Name == parameter.Name);
        if (!Flattens(body.Value))
            return [new Field(body.Name, Place.Body, null, parameter) { Member = body, Number = body.Number }];
        return wire.Requests.Single(message => message.Id == body.Value.Type).Members.Select(member =>
            new Field(member.Name, Place.Body, member.Name, parameter) { Member = member, Number = member.Number });
    }

    private static bool Flattens(WireShape.Value body) =>
        body.Form == WireShape.Form.Object && !body.Nullable && body.ThreeState == WireShape.ThreeState.None;

    private static IEnumerable<string> Clashes(IEnumerable<Field> fields) =>
        fields.GroupBy(field => field.Name, System.StringComparer.Ordinal)
            .Where(named => named.Count() > 1)
            .Select(named => named.Key + ": " + string.Join(" and ", named.Select(Source)) + " give one name");

    private static string Source(Field field) => field.Place switch
    {
        Place.Route => "the route " + (field.Parameter is null ? "token" : "parameter") + " '" + field.Name + "'",
        Place.Query => "the query parameter '" + field.Name + "'",
        _ => (field.RestName is null ? "" : "the member '" + field.RestName + "' of ")
            + "the body parameter '" + field.Parameter!.Name + "'",
    };
}
