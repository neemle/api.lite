namespace Neemle.Api.Lite
{
    public class Pat
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public string Name { get; set; } = "";
    }

    public static class ProjectOfKinds
    {
        public const string WorkItem = "work_item";
        public const string Milestone = "milestone";
        public const string Sprint = "sprint";
        public const string SpecNode = "spec_node";
        public const string Comment = "comment";
        public const string SprintGoal = "sprint_goal";
        public const string HumanTimer = "human_timer";
        public const string ExecutionPlan = "execution_plan";
        public const string WorkResult = "work_result";
        public const string HandoffNote = "handoff_note";
        public const string Attachment = "attachment";
        public const string AgentRun = "agent_run";
        public const string SpecSnapshot = "spec_snapshot";
    }
}

namespace MicroOrm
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
