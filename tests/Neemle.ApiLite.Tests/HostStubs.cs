namespace Neemle.ApiLite
{
    public class Pat
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public string Name { get; set; } = "";
    }

    public static class ResolvableKinds
    {
        public const string Parcel = "parcel";
        public const string Checkpoint = "checkpoint";
        public const string Batch = "batch";
        public const string Page = "page";
        public const string Comment = "comment";
        public const string Target = "target";
        public const string Timer = "timer";
        public const string Plan = "plan";
        public const string Report = "report";
        public const string Memo = "memo";
        public const string Attachment = "attachment";
        public const string Job = "job";
        public const string SpecSnapshot = "spec_snapshot";
    }
}

namespace SampleOrm
{
    public static class DbActor
    {
        public static IDisposable EnterUser(Guid userId) => new Scope();

        private sealed class Scope : IDisposable
        {
            public void Dispose() { }
        }
    }
}
