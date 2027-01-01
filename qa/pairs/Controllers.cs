using Neemle.ApiLite;

namespace Acme.Shop
{
    [ApiController("pairs")]
    public sealed class PairsController
    {
        [Get("")]
        public Task<Outcome<List<KeyValuePair<string, int>>>> Read() => null!;
    }
}
