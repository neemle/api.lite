using Neemle.ApiLite;

namespace Acme.Shop
{
    [ApiController("pairs")]
    public sealed class PairsController
    {
        [Get("")]
        public Task<Outcome<List<KeyValuePair<string, int>>>> Read() =>
            Task.FromResult(Outcome<List<KeyValuePair<string, int>>>.Ok([new("pair-key", 7)]));
    }
}
