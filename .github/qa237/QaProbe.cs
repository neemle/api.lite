using Neemle.ApiLite;

namespace Neemle.ApiLite
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GrpcAttribute : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class SoapAttribute : Attribute;
}

namespace ApiLiteDemo
{
    public sealed record QaChild(string? Name, int? Count);

    public sealed record QaRich(
        long Big, decimal Money, double Ratio, DateTime At, DateTimeOffset Offset, DateOnly Day, Guid Id,
        Dictionary<string, int> Map, List<QaChild> Children, QaChild? Missing, string Text);

    public sealed class QaDuplicate : Exception;

    public static class QaScope
    {
        private static readonly List<string> Log = [];

        public static void Note(string line)
        {
            lock (Log) Log.Add(line);
        }

        public static string Drain()
        {
            lock (Log)
            {
                var all = string.Join(",", Log);
                Log.Clear();
                return all;
            }
        }

        public static IDisposable Enter(Guid user)
        {
            Note("enter " + user);
            return new Exit();
        }

        private sealed class Exit : IDisposable
        {
            public void Dispose() => Note("exit");
        }
    }

    public static class QaView
    {
        public static string Render(string text) => text;
    }

    [ApiController("qa")]
    public sealed class QaController
    {
        public QaController(ItemStore store) => QaScope.Note("controller");

        [Grpc] [Soap] [Get("plain")]
        public Task<Outcome<QaRich>> Plain() => Task.FromResult(Outcome<QaRich>.Ok(new QaRich(
            long.MaxValue, 12345678901234567890.5000m, 0.1 + 0.2,
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(7),
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(3)), new DateOnly(2026, 12, 31),
            new Guid("abcdefab-cdef-abcd-efab-cdefabcdefab"), new Dictionary<string, int> { ["A b"] = 1 },
            [new QaChild(null, null), new QaChild("😀 <&> \" \\ é", 0)], null, "line\u2028sep\n€")));

        [Grpc] [Get("made")]
        public Task<Outcome<string>> Made() => Task.FromResult(Outcome<string>.Created("made"));

        [Grpc] [Get("dup")]
        public Task<Outcome<string>> Dup() => throw new QaDuplicate();

        [Grpc] [Authorize] [Get("mine")]
        public Task<Outcome<string>> Mine()
        {
            QaScope.Note("action");
            return Task.FromResult(Outcome<string>.Ok("mine"));
        }

        [McpTool("qa.missing", Description = "missing", Mask = "No such thing", View = typeof(QaView))]
        [Grpc] [Get("missing")]
        public Task<Outcome<string>> Missing() => Task.FromResult(Outcome<string>.NotFound("row 7 is gone"));

        [McpTool("qa.denied", Description = "denied", Mask = "No such thing", View = typeof(QaView))]
        [Grpc] [Get("denied")]
        public Task<Outcome<string>> Denied() => Task.FromResult(Outcome<string>.Forbidden("row 7 is not yours"));

        [Grpc] [Get("token")]
        public Task<Outcome<string>> Token(CancellationToken ct) =>
            Task.FromResult(Outcome<string>.Ok(ct.IsCancellationRequested ? "cancelled" : "live"));
    }
}
