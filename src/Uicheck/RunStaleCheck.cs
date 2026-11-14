using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Run;

namespace Uicheck.Cli;

// The stale check of a run, before anything is built (M3 plan, section 2): the warm host opens
// each target in the fixed session run-check and asks the cache command, tied to the target.
// A stale screen refuses the whole run unless the operator allows it; a page that left its
// screen, a login that expired, a busy host or any other answer of the host ends the run.
// The run command holds the run lock through the check, and no other command may name the
// session (Program refuses it), so nothing else drives its page meanwhile.
internal static class RunStaleCheck
{
    // The session of the check: one fixed name, because the host never removes a session,
    // and never the session of the agent, whose page and marks stay as they are.
    internal const string Session = "run-check";

    // The line of a host that gave no reply at all.
    private const string NoReply = "host did not answer";

    // The argument of the cache command that clears the cache and gives a fresh context.
    private const string CacheClear = "clear";

    // The argument after the clear that sends the page to about:blank first and leaves the
    // fresh page there: nothing is reopened, so the clear holds the one queue of the host,
    // which the sessions of the agent wait on, as briefly as it can.
    private const string CacheClearBlank = "blank";

    // Checks every category of the run, in order. The context of the session is cleared
    // first (cache clear blank: the page goes to about:blank, the HTTP cache, the cache
    // storage and the service workers of the site go, and the session gets a fresh blank
    // context), so no bundle an earlier check kept is judged again. Then a screen of the layer is opened by its id, and the categories that
    // carry the name of the site open the base URL of the site once; the cache is asked to
    // judge only a page still where its target sends it. All categories are checked before
    // the verdict.
    internal static async Task<StaleCheck> RunAsync(
        Func<string, string[], CancellationToken, Task<HostReply?>> send,
        IReadOnlyList<string> categories,
        IParkLayer? layer,
        Uri baseUrl,
        bool allowStale,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(baseUrl);

        Answer cleared = await AskAsync(send, "cache", [CacheClear, CacheClearBlank], cancellationToken).ConfigureAwait(false);
        if (cleared.Code is not ExitCode.Ok)
        {
            return StaleCheck.Ended(cleared);
        }

        List<StaleScreen> stale = [];
        bool unknown = false;
        foreach ((string category, string target) in Targets(categories, layer, baseUrl))
        {
            (Verdict verdict, Answer answer) = await CheckAsync(send, category, target, cancellationToken)
                .ConfigureAwait(false);
            switch (verdict)
            {
                case Verdict.Fresh:
                    break;

                case Verdict.Stale:
                    {
                        stale.Add(new StaleScreen(category, answer.Line));
                        break;
                    }

                case Verdict.Unknown:
                    {
                        unknown = true;
                        break;
                    }

                default:
                    return StaleCheck.Ended(answer);
            }
        }

        if (stale.Count is not 0)
        {
            return allowStale
                ? StaleCheck.Passed(RunFreshness.Allowed)
                : StaleCheck.Ended(RunAnswer.Stale(stale, categories.Count));
        }

        return StaleCheck.Passed(unknown ? RunFreshness.Unknown : RunFreshness.Yes);
    }

    // What is opened, per category checked: a screen of the layer by its id, and the base URL
    // of the site once for the categories that carry the name of the site.
    private static List<(string Category, string Target)> Targets(
        IReadOnlyList<string> categories, IParkLayer? layer, Uri baseUrl)
    {
        List<(string Category, string Target)> targets = [];
        bool siteOpened = false;
        foreach (string category in categories)
        {
            bool screen = layer is not null && string.Equals(layer.Category(category), category, StringComparison.Ordinal);
            if (screen || !siteOpened)
            {
                targets.Add((category, screen ? category : baseUrl.AbsoluteUri));
                siteOpened |= !screen;
            }
        }

        return targets;
    }

    // One target: opened, then judged by the cache only while the page is still where the
    // target sends it. A page that left it is the fixed line of the category; any other
    // answer that is no verdict ends the run with it.
    private static async Task<(Verdict Verdict, Answer Answer)> CheckAsync(
        Func<string, string[], CancellationToken, Task<HostReply?>> send,
        string category,
        string target,
        CancellationToken cancellationToken)
    {
        Answer opened = await AskAsync(send, "open", [target], cancellationToken).ConfigureAwait(false);
        if (opened.Code is not ExitCode.Ok)
        {
            return (Verdict.Other, opened);
        }

        Answer cache = await AskAsync(send, "cache", [CacheCommand.Expect, target], cancellationToken)
            .ConfigureAwait(false);
        return string.Equals(cache.Line, CacheCommand.PageLeft, StringComparison.Ordinal)
            ? (Verdict.Other, RunAnswer.StaleCheckFailed(category))
            : (Judge(cache), cache);
    }

    // The verdict of one answer of the cache command: fresh, stale (exit 1 with stale=yes),
    // unknown (stale=unknown, or a site without build settings), or another answer that
    // ends the run.
    private static Verdict Judge(Answer cache)
    {
        if (CacheCommand.IsFresh(cache))
        {
            return Verdict.Fresh;
        }

        string? verdict = CacheCommand.Verdict(cache.Line);
        return (cache.Code, verdict) switch
        {
            (ExitCode.CheckFalse, "yes") => Verdict.Stale,
            (ExitCode.Ok, "unknown") => Verdict.Unknown,
            (ExitCode.Usage, null) when cache.Line.StartsWith("no build settings", StringComparison.Ordinal) =>
                Verdict.Unknown,
            _ => Verdict.Other,
        };
    }

    // One question to the host in the session of the check, as an answer.
    private static async Task<Answer> AskAsync(
        Func<string, string[], CancellationToken, Task<HostReply?>> send,
        string command,
        string[] args,
        CancellationToken cancellationToken)
    {
        HostReply? reply = await send(command, args, cancellationToken).ConfigureAwait(false);
        return reply is null
            ? new Answer(NoReply, ExitCode.Unavailable)
            : new Answer(reply.Line, (ExitCode)reply.Code);
    }

    // What one answer of the cache command says about its screen.
    private enum Verdict
    {
        Fresh,
        Stale,
        Unknown,
        Other,
    }
}
