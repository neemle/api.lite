using Microsoft.Extensions.DependencyInjection;
using Xunit;

// Host types named by words C# reserves. CS8981 is about lower-case type names, which these have to be.
#pragma warning disable CS8981
namespace Neemle.ApiLite.Tests.@event
{
    public sealed class @class;

    public interface @lock;

    public static class @new<T>
    {
        public sealed class @int;
    }
}
#pragma warning restore CS8981

namespace Neemle.ApiLite.Tests
{
    [Trait("Layer", "Unit")]
    [Trait("Review", "APIL-138 FULL 2")]
    public sealed class ReservedWordServiceTests
    {
        [Fact(DisplayName = "[UC-031] [APIL-138 AC3] a missing service is written with @ before every name C# reserves")]
        public void Reserved_words_are_escaped()
        {
            var registered = new ServiceCollection().BuildServiceProvider()
                .GetRequiredService<IServiceProviderIsService>();
            var module = new ApiLiteModule(
                "words", _ => { }, "", "",
                [
                    new ApiLiteRequirement(typeof(IPatMapper<@event.@class>), "Tools.Run"),
                    new ApiLiteRequirement(typeof(@event.@lock), "Tools.Hold"),
                    new ApiLiteRequirement(typeof(IPatMapper<@event.@new<int>.@int>), "Tools.Count"),
                ]);

            var refused = string.Join("\n", ApiLiteExtensions.Missing(registered, [module]));

            Assert.Contains(
                "AddSingleton<Neemle.ApiLite.IPatMapper<Neemle.ApiLite.Tests.@event.@class>, YourImplementation>()",
                refused);
            Assert.Contains("AddSingleton<Neemle.ApiLite.Tests.@event.@lock, YourImplementation>()", refused);
            Assert.Contains(
                "AddSingleton<Neemle.ApiLite.IPatMapper<Neemle.ApiLite.Tests.@event.@new<System.Int32>.@int>, "
                + "YourImplementation>()", refused);
        }
    }
}
