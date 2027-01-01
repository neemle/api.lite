using Neemle.ApiLite;

namespace Acme.Shop
{
    public enum Status { Draft, Open, Closed }

    public sealed record Money(decimal Amount, string Currency);

    public sealed record Line(string Sku, int Quantity, Money Price);

    public sealed record Order(
        Guid Id, string Title, Status Status, IReadOnlyList<Line> Lines, DateTimeOffset Created,
        IReadOnlyDictionary<string, string> Tags, TimeSpan Wait, Guid? Parent);

    public sealed record NewOrder(string Title, IReadOnlyList<Line> Lines, DateOnly Due, DayOfWeek Day);

    public sealed record OrderPatch(Optional<string> Title, Status? Status);

    public sealed record Address(string City, Address? Previous);

    public sealed record Customer(string Name, Address Home, List<Order> Orders);

    public sealed record Paged<T>(IReadOnlyList<T> Items, int Total);

    [ApiController("catalog")]
    public sealed class CatalogController
    {
        [Grpc] [Soap] [Get("lines")]
        public Task<Outcome<Paged<Line>>> Lines() => null!;

        [Grpc] [Soap] [Get("money")]
        public Task<Outcome<Paged<Money>>> Prices() => null!;
    }

    [ApiController("orders")]
    public sealed class OrdersController
    {
        [Grpc] [Soap] [Get("{id}")]
        public Task<Outcome<Order>> Get(Guid id, CancellationToken token) => null!;

        [Grpc] [Soap] [Get("")]
        public Task<Outcome<IReadOnlyList<Order>>> List(string? q, int page = 1, bool open = false) => null!;

        [Grpc] [Soap] [Post("")]
        public Task<Outcome<Order>> Create(NewOrder order) => null!;

        [Grpc] [Soap] [Put("{id}")]
        public Task<Outcome<Order>> Patch(Guid id, OrderPatch patch) => null!;

        [Grpc] [Soap] [Delete("{id}")]
        public Task<Outcome<bool>> Remove(Guid id) => null!;

        [Grpc] [Soap] [Post("bulk")]
        public Task<Outcome<List<Line>>> Bulk(List<Line> lines) => null!;
    }

    [GrpcService("acme.crm", "Crm")]
    [SoapService("urn:acme:crm", "Crm")]
    [ApiController("customers")]
    public sealed class CustomersController
    {
        [Grpc("Fetch")] [Soap("Fetch")] [Get("{id}")]
        public Task<Outcome<Customer>> Get(Guid id) => null!;

        [Grpc] [Soap] [Post("")]
        public Task<Outcome<Customer?>> Save(Customer customer) => null!;
    }
}
