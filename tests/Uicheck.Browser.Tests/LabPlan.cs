using System.Text;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Browser.Tests;

// A plan of the given steps run by the runner of the core through the host of a lab, in one session: the steps reach
// the host as their words, the way the executable forwards them once its parser passed them.
internal static class LabPlan
{
    public static async Task<PlanRunResult> RunAsync(LabHost lab, string session, string steps, CancellationToken cancellationToken)
    {
        PlanRunResult result = await RunAsync(lab, session, steps, asks: null, cancellationToken);
        return result;
    }

    // The same with the ask queue of the site: a main step that missed its address files an ask there.
    public static async Task<PlanRunResult> RunAsync(LabHost lab, string session, string steps, IAskStore? asks, CancellationToken cancellationToken)
    {
        string json = "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"],\"steps\":[" + steps + "]}";
        PlanCompileResult compiled = PlanCompiler.Compile(
            Encoding.UTF8.GetBytes(json),
            new PlanCompileOptions { Now = TimeProvider.System.GetUtcNow() },
            new Forwarding());
        Assert.True(compiled.Plan is not null, compiled.Refusal);
        PlanRunResult result = await PlanRunner.RunAsync(compiled.Plan, new Sender(lab, session), TimeProvider.System, asks, cancellationToken);
        return result;
    }

    // The parser of the command line, as far as a plan of these tests needs it: the words after "--" are forwarded.
    private sealed class Forwarding : IPlanParser
    {
        public string? Check(IReadOnlyList<string> words, out IReadOnlyList<string> args)
        {
            int dash = words.ToList().IndexOf("--");
            args = dash < 0 ? [] : [.. words.Skip(dash + 1)];
            return null;
        }
    }

    // The steps go to the host of the lab in the session of the plan.
    private sealed class Sender(LabHost lab, string session) : IPlanHost
    {
        public async Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            HostReply reply = await lab.AskAsync(session, [command, .. args]);
            return reply;
        }
    }
}
