using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-268: a controller of the given types and actions, with the field-number marker the library does not ship yet.
internal static class WireFactsFixture
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Neemle.ApiLite
        {
            [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
            public sealed class GrpcFieldAttribute : Attribute
            {
                public GrpcFieldAttribute() { }
                public GrpcFieldAttribute(int number) { }
                public GrpcFieldAttribute(string name) { }
            }
        }

        namespace Shapes
        {
        /*types*/

        [ApiController("wire")]
        public sealed class Actions
        {
        /*actions*/
        }
        }
        """;

    internal static CSharpCompilation Compile(string types, string actions, bool platform = false) =>
        GeneratorCompileHarness.Compile(
            "WireFactsFixture",
            Source.Replace("/*types*/", types, StringComparison.Ordinal)
                .Replace("/*actions*/", actions, StringComparison.Ordinal),
            platform ? GeneratorCompileHarness.PlatformReferences() : McpGoldenReferences.All());

    internal static WireShape.Message Single(IEnumerable<WireShape.Message> messages, string name) =>
        Assert.Single(messages, message => message.Name == name);

    internal static WireShape.Member Member(WireShape.Message message, string name) =>
        Assert.Single(message.Members, member => member.Name == name);
}
