using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Browser;

/// <summary>
/// The optional wait of the ad-hoc reads, find and get: <c>--within</c> gives the seconds
/// a read that misses keeps trying again, with the rhythm of the retries of a plan (a tick
/// of <see cref="PlanContract.RetryMilliseconds"/> milliseconds, at most
/// <see cref="PlanContract.MaxWithinSeconds"/> seconds). The command line parses the
/// option for find and get and forwards it as words, and the two reads read it out of
/// their words and hold the retry loop they share.
/// </summary>
public static class Within
{
    /// <summary>
    /// The word of the option of the reads; one word of seconds follows it.
    /// </summary>
    public const string Option = "--within";

    /// <summary>
    /// The line of a value of the option that is no seconds of a read: the command line
    /// says it on a word outside the seconds the reads wait.
    /// </summary>
    public const string BadSeconds = "--within takes seconds above 0 and at most 30";

    /// <summary>
    /// Reads the seconds of a word of the option: invariant text (2, 1.5), more than 0 and
    /// at most the most the plan retries hold. False for any other word: the words of the
    /// command then behave as they do without the option.
    /// </summary>
    /// <param name="word">The word that follows the option.</param>
    /// <param name="seconds">The seconds of the wait.</param>
    /// <returns>True when the word is seconds of a read.</returns>
    public static bool TrySeconds(string? word, out double seconds)
    {
        return double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)
            && seconds > 0
            && seconds <= PlanContract.MaxWithinSeconds;
    }

    /// <summary>
    /// The words of a command with its option read out: every <see cref="Option"/> word
    /// that a word of seconds follows is taken away, wherever it stands, and the seconds
    /// of the last one taken are given (zero when none was taken). Anything else stays as
    /// it is: a word that follows the option and is no seconds of a read is a stray word,
    /// as the command takes it without the option.
    /// </summary>
    /// <param name="args">The words of the command, as they came.</param>
    /// <param name="seconds">The seconds of the option; zero when the words hold none.</param>
    /// <returns>The words the command takes.</returns>
    public static string[] WithoutOption(IReadOnlyList<string> args, out double seconds)
    {
        ArgumentNullException.ThrowIfNull(args);

        List<string> words = [];
        seconds = 0;
        for (int index = 0; index < args.Count; index++)
        {
            if (string.Equals(args[index], Option, StringComparison.Ordinal)
                && index + 1 < args.Count
                && TrySeconds(args[index + 1], out double taken))
            {
                index++;
                seconds = taken;
                continue;
            }

            words.Add(args[index]);
        }

        return [.. words];
    }

    /// <summary>
    /// A read of a command that may wait: it reads once, and while its answer is a miss
    /// that waiting may improve and its wait still holds one tick of the retries, it reads
    /// again after the tick, the deadline measured with the clock of the session and the
    /// sleeps stopped by the token. The word of the wait rides the answer of the try that
    /// answers: the whole milliseconds from the first send to that one, cut at the
    /// millisecond, and only when a try was waited for. A read that answers at once
    /// answers as it does without the wait.
    /// </summary>
    /// <param name="read">One read of the command: its answer, and whether the answer is a
    /// miss that waiting may improve.</param>
    /// <param name="within">The seconds a miss may take to answer.</param>
    /// <param name="time">The clock of the session the command runs in.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the try that ended the tries.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> ReadAsync(
        Func<Task<(Answer Answer, bool Misses)>> read,
        TimeSpan within,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(time);

        long start = time.GetTimestamp();
        TimeSpan retry = TimeSpan.FromMilliseconds(PlanContract.RetryMilliseconds);
        int tries = 0;
        while (true)
        {
            (Answer answer, bool misses) = await read().ConfigureAwait(false);
            tries++;
            if (!misses || time.GetElapsedTime(start) + retry > within)
            {
                return tries is 1 ? answer : Waited(answer, start, time);
            }

            await Task.Delay(retry, time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The answer of a read that was waited for: the word of the wait rides after its line,
    // the whole milliseconds from the first send to the try that answered.
    private static Answer Waited(Answer answer, long start, TimeProvider time)
    {
        return new Answer(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{answer.Line} waited-{(long)time.GetElapsedTime(start).TotalMilliseconds}"),
            answer.Code);
    }
}
