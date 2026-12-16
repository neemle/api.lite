using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite.Tests;

internal sealed class StartUpRoutes(IServiceProvider services) : IEndpointRouteBuilder
{
    public IServiceProvider ServiceProvider { get; } = services;

    public ICollection<EndpointDataSource> DataSources { get; } = [];

    public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();
}
