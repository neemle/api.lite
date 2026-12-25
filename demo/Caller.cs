// What this file shows
//   One action on both surfaces that names the personal access token of its call. [CurrentPat] is never sent by a
//   caller: on MCP it holds what the application's IPatMapper makes of the token (DemoPatMapper in Auth.cs, registered
//   by DemoProviders), and on REST it is null. The action is public, so an anonymous REST call answers "none". MCP on
//   this demo still needs authentication, and an authenticated call without a personal access token answers "none".

using Neemle.ApiLite;

namespace ApiLiteDemo;

public sealed record CallerToken(string Token);

public static class CallerView
{
    public static string Render(CallerToken caller) => "token " + caller.Token;
}

[ApiController("caller")]
public class CallerController
{
    [McpTool("caller.token", Description = "Name the personal access token of this call.",
        Mask = "The token could not be read", View = typeof(CallerView))]
    [Get("")]
    public Task<Outcome<CallerToken>> Token([CurrentPat] DemoPat? pat) =>
        Task.FromResult(Outcome<CallerToken>.Ok(new CallerToken(pat?.Id ?? "none")));
}
