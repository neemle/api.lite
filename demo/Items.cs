// What this file shows
//   The items API of the demo, declared once (the fields defined at run time are in Fields.cs). ItemsController is an
//   ordinary class; the attributes on it and on its methods are all the generators read. From them the build writes the
//   REST endpoints, the OpenAPI fragments and, for the three methods marked [McpTool], the MCP tools; MapApiLite() in
//   Program.cs serves all three.
//
// What to notice
//   - Every action returns Task<Outcome<T>>. Outcome<T>.Ok carries the value; Invalid and NotFound carry a message.
//     The same Outcome answers both surfaces: an HTTP status with {"error": "..."} on REST, a tool error on MCP.
//   - [ApiParam("...")] on an action parameter is published as its description in OpenAPI and in the MCP argument
//     schema; on a property of a body record it describes that member's MCP argument in tools/list.
//   - No JSON code: the generator writes a json.lite reader and writer for every request body and every Outcome<T>
//     value at build time (NativeAOT has no reflection-based serializer), so nothing is listed by hand.
//   - [McpTenancy] is required on every MCP tool; TenantFree with a Reason says the tool touches no tenant.

using Neemle.ApiLite;
using Neemle.JsonLite;

namespace ApiLiteDemo;

public sealed record Item(Guid Id, string Name, int Quantity, IReadOnlyDictionary<string, object> Fields);

public sealed record ItemList(IReadOnlyList<Item> Items);

// The structuredContent of items.list: a typed record the view returns and the generated codec writes, so the demo holds
// no JSON for it either.
public sealed record ItemListSummary(int Count, IReadOnlyList<string> Names);

// items.inspect answers with the kind of the value it was sent and the value itself, written back as it arrived.
public sealed record Inspected(string Kind, JsonLiteValue Value);

// Fields holds the values of the fields defined at run time (Fields.cs). [McpConfiguredMap] marks it as the one
// container whose keys the application decides: OpenAPI and the MCP argument schema publish it as an object of scalars.
public sealed record NewItem(
    [property: ApiParam("what the item is called")] string Name,
    [property: ApiParam("how many of it there are")] int Quantity,
    [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields = null);

// The storage: an in-memory dictionary behind a lock, registered as a singleton in Program.cs.
public sealed class ItemStore
{
    private readonly Dictionary<Guid, Item> items = [];
    private readonly Lock gate = new();

    public ItemList All() { lock (gate) return new([.. items.Values.OrderBy(i => i.Name, StringComparer.Ordinal)]); }

    public Item? Find(Guid id) { lock (gate) return items.GetValueOrDefault(id); }

    public Item Add(NewItem n, Dictionary<string, object> fields) { lock (gate) { var item = new Item(Guid.NewGuid(), n.Name, n.Quantity, fields); items[item.Id] = item; return item; } }

    public Item? Replace(Guid id, NewItem n, Dictionary<string, object> fields) { lock (gate) return items.ContainsKey(id) ? items[id] = new(id, n.Name, n.Quantity, fields) : null; }

    public Item? Remove(Guid id) { lock (gate) return items.Remove(id, out var gone) ? gone : null; }
}

// How an MCP tool shows its result as text (the View of [McpTool]); the JSON form is the generated codec.
public static class ItemView
{
    public static string Render(Item item) =>
        $"{item.Name} x{item.Quantity} ({item.Id})" + string.Concat(item.Fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => " " + f.Key + "=" + Convert.ToString(f.Value, System.Globalization.CultureInfo.InvariantCulture)));

    public static string Render(ItemList list) => list.Items.Count == 0 ? "no items" : string.Join("\n", list.Items.Select(Render));

    // Named by Structured = "Summary" on items.list. Returning null would leave the structuredContent out.
    public static ItemListSummary Summary(ItemList list) => new(list.Items.Count, [.. list.Items.Select(i => i.Name)]);

    public static string RenderInspected(Inspected inspected) => inspected.Kind + ": " + inspected.Value.ToJsonString();
}

// "items" is the controller prefix, under the default global prefix /api/v1: [Get("{id}")] answers GET /api/v1/items/{id}.
// The constructor parameter is resolved from dependency injection for each request.
[ApiController("items")]
public class ItemsController(ItemStore store, FieldRegistry registry)
{
    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the demo has no tenants")]
    [McpTool("items.list", Description = "List every item.", Mask = "Items are unavailable",
        View = typeof(ItemView), Structured = "Summary")]
    [Get("")]
    public Task<Outcome<ItemList>> List() => Task.FromResult(Outcome<ItemList>.Ok(store.All()));

    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the demo has no tenants")]
    [McpTool("items.get", Description = "Read one item by id.", Mask = "Item not found",
        View = typeof(ItemView))]
    [Get("{id}")]
    public Task<Outcome<Item>> Get([ApiParam("item id")] Guid id) =>
        Task.FromResult(store.Find(id) is { } item ? Outcome<Item>.Ok(item) : Outcome<Item>.NotFound("Item not found"));

    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the demo has no tenants")]
    [McpTool("items.create", Description = "Create an item.", Mask = "Item could not be created",
        View = typeof(ItemView))]
    [Post("")]
    public Task<Outcome<Item>> Create(NewItem body) =>
        Task.FromResult(Check(body, out var fields) ?? Outcome<Item>.Ok(store.Add(body, fields)));

    // A JsonLiteValue parameter takes any JSON: the REST body and the MCP argument "value" alike, published with no type (a body parameter carries no [ApiParam], so no description either).
    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the demo has no tenants")]
    [McpTool("items.inspect", Description = "Name the kind of any JSON value.", Mask = "The value could not be read",
        View = typeof(ItemView), Render = "RenderInspected")]
    [Post("inspect")]
    public Task<Outcome<Inspected>> Inspect(JsonLiteValue value) =>
        Task.FromResult(Outcome<Inspected>.Ok(new Inspected(value.Kind.ToString(), value)));

    // REST only: no [McpTool], so no MCP tool is generated for these two. Removing an item needs a signed-in caller
    // ([Authorize], chapter 5): without the bearer token of Auth.cs the generated endpoint answers 401.
    [Put("{id}")]
    public Task<Outcome<Item>> Replace([ApiParam("item id")] Guid id, NewItem body) =>
        Task.FromResult(Check(body, out var fields) ?? (store.Replace(id, body, fields) is { } item ? Outcome<Item>.Ok(item) : Outcome<Item>.NotFound("Item not found")));

    [Authorize]
    [Delete("{id}")]
    public Task<Outcome<Item>> Remove([ApiParam("item id")] Guid id) =>
        Task.FromResult(store.Remove(id) is { } item ? Outcome<Item>.Ok(item) : Outcome<Item>.NotFound("Item not found"));

    private Outcome<Item>? Check(NewItem body, out Dictionary<string, object> fields) =>
        registry.Check(body.Fields, out fields) is { } refused ? Outcome<Item>.Invalid(refused)
        : string.IsNullOrWhiteSpace(body.Name) ? Outcome<Item>.Invalid("name is required")
        : body.Quantity < 0 ? Outcome<Item>.Invalid("quantity must not be negative")
        : null;
}

// The MCP server: one line. [McpToolHost] marks the class the generator completes with the tool catalogue and the typed
// dispatcher of every [McpTool] above; McpHost (from the package) answers JSON-RPC (initialize, tools/list, tools/call)
// and admits TenantFree tools. MapApiLite() serves it on POST /mcp. A tool scoped to a tenant (Bound or Resolved)
// is refused until the class overrides AdmitTenancy, so nothing is reachable by default that should not be.
[McpToolHost]
public partial class DemoMcp : McpHost;
