using System.Text.Json.Serialization;
using Neemle.ApiLite;

namespace Acme.Shop
{
    public enum Rate { Mbps, MBps }

    public sealed record OrdersSearchResponse(string Id);

    public sealed record Legacy(
        [property: JsonPropertyName("order_id")] string Old,
        [property: JsonPropertyName("orderId")] string Current);

    public sealed record Link(Rate Rate);

    public sealed record Page<T>(IReadOnlyList<T> Items);

    public sealed record Customer(string Name);

    public sealed record Product(string Sku);

    [ApiController("exports")]
    public sealed class ExportsController
    {
        [Grpc] [Soap] [Get("file")]
        public Task<IResult> File() => Task.FromResult(Results.Text("file-ok"));

        [Grpc] [Soap] [Get("ctx")]
        public Task<Outcome<string>> Context(HttpContext context) => Task.FromResult(Outcome<string>.Ok("ctx-ok"));
    }

    [ApiController("cyr")]
    public sealed class CyrController
    {
        [Grpc] [Soap] [Get("")]
        public Task<Outcome<string>> Знайти() => Task.FromResult(Outcome<string>.Ok("cyr-ok"));
    }

    [ApiController("over")]
    public sealed class OverloadController
    {
        [Grpc] [Soap] [Get("{id}")]
        public Task<Outcome<string>> Read(Guid id) => Task.FromResult(Outcome<string>.Ok("one-ok"));

        [Grpc] [Soap] [Get("")]
        public Task<Outcome<string>> Read(int page) => Task.FromResult(Outcome<string>.Ok("many-ok"));
    }

    [ApiController("orders")]
    public sealed class OrdersController
    {
        [Grpc] [Soap] [Get("search")]
        public Task<Outcome<List<OrdersSearchResponse>>> Search() =>
            Task.FromResult(Outcome<List<OrdersSearchResponse>>.Ok([new("search-ok")]));

        [Grpc] [Soap] [Get("legacy")]
        public Task<Outcome<List<Legacy>>> Legacy() =>
            Task.FromResult(Outcome<List<Legacy>>.Ok([new("legacy-ok", "x")]));

        [Grpc] [Soap] [Get("link")]
        public Task<Outcome<Link>> Link() => Task.FromResult(Outcome<Link>.Ok(new Link(Rate.MBps)));
    }

    [ApiController("customers")]
    public sealed class CustomersController
    {
        [Grpc] [Get("")]
        public Task<Outcome<Page<Customer>>> List() =>
            Task.FromResult(Outcome<Page<Customer>>.Ok(new([new("customer-ok")])));
    }

    [ApiController("products")]
    public sealed class ProductsController
    {
        [Grpc] [Get("")]
        public Task<Outcome<Page<Product>>> List() =>
            Task.FromResult(Outcome<Page<Product>>.Ok(new([new("product-ok")])));
    }
}

namespace Acme.Shop.Admin
{
    [ApiController("admin/orders")]
    public sealed class OrdersController
    {
        [Grpc] [Soap] [Get("")]
        public Task<Outcome<string>> Audit() => Task.FromResult(Outcome<string>.Ok("admin-ok"));
    }
}
