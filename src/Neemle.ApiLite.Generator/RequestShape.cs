using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Neemle.ApiLite.Generator;

// APIL-269: the flat fields a caller of an action sends: one for each route and query parameter, one for a route token
// the model gate reads and no parameter takes and, for a body, one for each member of an object that takes no null and
// has no wrapper, else one for the body as a whole. It is made of values, the operation, the WireShape of the same
// action and the declared models, so it is a value too and holds no symbol. Two fields under one name are told in
// Reasons, for its reader to turn into the build error.
internal sealed record RequestShape(EquatableArray<RequestShape.Field> Fields, EquatableArray<string> Reasons)
{
    // Where REST reads the value from: the route values, the query values or the JSON body.
    internal enum Place { Route, Query, Body }

    // Name is what the caller sends the field as. RestName is the route value, the query value or the member of the
    // JSON body REST reads it as; a field that is the whole body has none. Parameter is the action's parameter the
    // field comes from, and null for a route token no parameter takes. Member is what WireShape says of the body
    // member, or of the body as a whole.
    internal sealed record Field(string Name, Place Place, string? RestName, Operation.Parameter? Parameter)
    {
        internal WireShape.Member? Member { get; init; }

        // What the model of a route token no parameter takes declares its id as.
        internal string? IdType { get; init; }

        // The field number pinned on what the field is made from.
        internal int? Number { get; init; }
    }

    // A gated token no parameter takes comes first; then the fields are in parameter order, the members of a flattened
    // body in wire order at its place.
    internal static RequestShape Of(Operation operation, WireShape wire, ModelDeclarations declarations)
    {
        var fields = Gated(operation, declarations)
            .Concat(operation.Parameters.SelectMany(parameter => Sent(parameter, wire)))
            .ToImmutableArray();
        return new RequestShape(fields, [.. Clashes(fields)]);
    }

    // The model gate reads its id from the route whether or not a parameter takes the token. Whether it runs, and for
    // which token, is REST's own decision (ModelHooks): with no plan there is no gate, and REST never reads the value.
    private static IEnumerable<Field> Gated(Operation operation, ModelDeclarations declarations)
    {
        var security = operation.Security;
        var tokens = ModelHooks.HookTokens(security.SkipResourceGates, security.ModelTokens);
        if (!ModelHooks.Runs(security.Authorize, tokens)
            || ModelHooks.Plan(tokens[0], security.Gates, security.DenialAudits, declarations) is not { } plan
            || operation.Parameters.Any(parameter => Takes(parameter, plan.Own.Token)))
            return [];
        return [new Field(plan.Own.Token, Place.Route, plan.Own.Token, null) { IdType = plan.Own.IdType }];
    }

    private static bool Takes(Operation.Parameter parameter, string token) =>
        parameter.Role == ParameterRole.Route
        && string.Equals(parameter.Name, token, System.StringComparison.OrdinalIgnoreCase);

    // A parameter of any other role is supplied by the server, and a caller sends nothing for it.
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

    // A body object with no members gives no field: WireShape.Bodies still says that the action has a body.
    private static IEnumerable<Field> Body(Operation.Parameter parameter, WireShape wire)
    {
        var body = wire.Bodies.Single(one => one.Name == parameter.Name);
        if (!Flattens(body.Value))
            return [new Field(body.Name, Place.Body, null, parameter) { Member = body, Number = body.Number }];
        return wire.Requests.Single(message => message.Id == body.Value.Type).Members.Select(member =>
            new Field(member.Name, Place.Body, member.Name, parameter) { Member = member, Number = member.Number });
    }

    // A body in a wrapper (ThreeState, as Optional<T>) may be null, so what the wrapper holds is not flattened either.
    private static bool Flattens(WireShape.Value body) =>
        body.Form == WireShape.Form.Object && !body.Nullable && body.ThreeState == WireShape.ThreeState.None;

    // One name is one spelling: names that differ in case are two, as the keys of a JSON object are.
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
