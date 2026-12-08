// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
using System;
using System.Linq;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SecRouteTokenNameParityTests
{
    [Theory]
    [InlineData("tenants/{tenant-id}/things", "tenant-id")]
    [InlineData("tenants/{tenantId-extra}/things", "tenantId-extra")]
    [InlineData("tenants/{tenant.id}/things", "tenant.id")]
    [InlineData("tenants/{tenant id}/things", "tenant id")]
    [InlineData("tenants/{:tenantId}/things", ":tenantId")]
    [InlineData("tenants/{=tenantId}/things", "=tenantId")]
    [InlineData("tenants/{tenant$id}/things", "tenant$id")]
    [InlineData("tenants/{tenant🧪id}/things", "tenant🧪id")]
    [InlineData("tenants/{tenant-id:guid}", "tenant-id")]
    [InlineData("tenants/{tenant-id?}", "tenant-id")]
    [InlineData("tenants/{tenant-id=value}", "tenant-id")]
    [InlineData("tenants/{**tenant-id}", "tenant-id")]
    [InlineData("scopes/{scope-id}", "scope-id")]
    public void Parameter_names_match_AspNetCore(string template, string expected)
    {
        var frameworkNames = RoutePatternFactory.Parse(template).Parameters.Select(p => p.Name).ToArray();

        Assert.Equal(expected, Assert.Single(frameworkNames));

        Assert.Equal(frameworkNames, RouteTokenReader.Names(template).ToArray());
    }

    [Theory]
    [InlineData("tenant-id", "tenants/{tenant-id}/things")]
    [InlineData("scope-id", "scopes/{scope-id}/things")]
    [InlineData(":tenantId", "tenants/{:tenantId}/things")]
    [InlineData("=tenantId", "tenants/{=tenantId}/things")]
    public void Configured_security_token_is_not_lost(string configuredToken, string template)
    {
        var frameworkNames = RoutePatternFactory.Parse(template).Parameters.Select(p => p.Name);

        Assert.Contains(configuredToken, frameworkNames, StringComparer.OrdinalIgnoreCase);

        Assert.Contains(configuredToken, RouteTokenReader.Names(template), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("tenantId", "things/{tenantId-extra}")]
    [InlineData("tenantId", "things/{tenantId.other}")]
    [InlineData("scopeId", "things/{scopeId-extra}")]
    [InlineData("tenant", "things/{tenant-id}")]
    public void Reader_does_not_invent_security_tokens(string configuredToken, string template)
    {
        var frameworkNames = RoutePatternFactory.Parse(template).Parameters.Select(p => p.Name);

        Assert.DoesNotContain(configuredToken, frameworkNames, StringComparer.OrdinalIgnoreCase);

        Assert.DoesNotContain(configuredToken, RouteTokenReader.Names(template), StringComparer.OrdinalIgnoreCase);
    }
}
