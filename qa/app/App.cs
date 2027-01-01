using Neemle.ApiLite;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddApiLite(o => { o.Title = "qa"; o.Version = "1"; });
var app = builder.Build();
app.MapApiLite();
app.Run();

namespace Neemle.ApiLite
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GrpcAttribute(string? method = null) : Attribute
    {
        public string? Method => method;
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class SoapAttribute(string? operation = null) : Attribute
    {
        public string? Operation => operation;
    }
}

namespace Acme.Shop
{
    public class Entity
    {
        public Guid Id { get; set; }
        public virtual string Code { get; set; } = "";
    }

    public sealed class Line : Entity
    {
        [Neemle.ApiLite.Validation.Required] public string Sku { get; set; } = "";
        public override string Code { get; set; } = "";
    }

    public record Stamped(Guid Id);

    public sealed record Order(Guid Id, List<Line> Lines, string Title) : Stamped(Id);

    public sealed class Summary : Entity
    {
        public string Label => Code + Id;
    }

    [ApiController("orders")]
    public sealed class OrdersController
    {
        [Grpc] [Soap] [Post("lines")]
        public Task<Outcome<List<Line>>> Lines(List<Line> lines) => Task.FromResult(Outcome<List<Line>>.Ok(lines));

        [Grpc] [Soap] [Post("")]
        public Task<Outcome<Order>> Create(Order order) => Task.FromResult(Outcome<Order>.Ok(order));

        [Grpc] [Soap] [Post("all")]
        public Task<Outcome<List<Order>>> All(List<Order> orders) =>
            Task.FromResult(Outcome<List<Order>>.Ok(orders));

        [Grpc] [Soap] [Post("summary")]
        public Task<Outcome<List<Summary>>> Sum(List<Summary> all) => Task.FromResult(Outcome<List<Summary>>.Ok(all));
    }
}
