using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Output;

namespace Uicheck.Core.Park;

/// <summary>
/// The export command: the steps of the span of a journal become a Markdown record at the
/// path the command names. One numbered step per line of the journal, and the pictures the
/// shots of the span name copied under <c>shots/</c> beside the record, so the links of the
/// steps resolve. A plan <c>uicheck-plan/1</c> to replay is written when it is asked for:
/// one step per line the contract of the plan takes, first, so the record is never written
/// beside a plan that is not there. Everything is read from the files of the state alone;
/// the record is only what the journal and the pictures hold.
/// </summary>
public static class JournalExport
{
    // The number of characters a path of the export may show in an answer.
    private const int MaxShownPath = 4096;

    // The mode of the directory of the shots: the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The UTF-8 of a record and of a plan: no byte order mark.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Runs the export command.
    /// </summary>
    /// <param name="arguments">The arguments of the command.</param>
    /// <returns>The answer: one line and the exit code.</returns>
    public static Answer Run(JournalExportArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return Checked(arguments, out Places places) is { } refusal ? Usage(refusal) : Export(arguments, places);
    }

    // The marks and the paths the command line gave, checked; null when they fit, the line
    // of the refusal otherwise. The places of the files come out with it.
    private static string? Checked(JournalExportArguments arguments, out Places places)
    {
        places = new Places(string.Empty, string.Empty, string.Empty);
        if (arguments.FromMark is { } from && from < 1)
        {
            return MarkLine(from);
        }

        if (arguments.ToMark is { } to && to < 1)
        {
            return MarkLine(to);
        }

        if (arguments.FromMark is { } first && arguments.ToMark is { } last && first > last)
        {
            return string.Create(CultureInfo.InvariantCulture, $"bad marks: {first} is after {last}");
        }

        if (arguments.MarkdownPath.Length is 0
            || !TryPlace(arguments.MarkdownPath, out string mdFull, out string mdDirectory))
        {
            return "bad md path";
        }

        string planFull = string.Empty;
        if (arguments.PlanPath is { } planPath)
        {
            if (planPath.Length is 0 || !TryPlace(planPath, out planFull, out _))
            {
                return "bad plan path";
            }

            if (arguments.PlanBuilder is null)
            {
                return "no plan builder";
            }
        }

        places = new Places(mdFull, mdDirectory, planFull);
        return null;
    }

    // The export of a span that passed the checks: the plan first, then the record, so the
    // record is never written beside a plan that is not there.
    private static Answer Export(JournalExportArguments arguments, Places places)
    {
        JournalResult journal = JournalReader.ReadSpan(arguments.JournalPath, arguments.FromMark, arguments.ToMark);
        if (journal.Steps is not { } steps)
        {
            return Usage(journal.Error ?? "no journal");
        }

        int shots = CopyShots(steps, arguments.StateDirectory, Path.Combine(places.Directory, "shots"));

        JournalPlanResult? plan = null;
        if (arguments.PlanPath is not null)
        {
            (plan, byte[]? bytes) = arguments.PlanBuilder!(arguments.Site, arguments.Session, steps);
            if (bytes is { } planBytes && WriteNew(places.Plan, planBytes, "plan") is { } planNotWritten)
            {
                return Usage(planNotWritten);
            }
        }

        string markdown = JournalMarkdown.Render(arguments.Session, arguments.Site, steps, plan, arguments.PlanPath);
        if (WriteNew(places.Markdown, _utf8.GetBytes(markdown), "md") is { } notWritten)
        {
            return Usage(notWritten);
        }

        return Placed(places.Markdown, steps.Count, shots, plan, places.Plan);
    }

    // The answer of an export that wrote its record.
    private static Answer Placed(
        string mdFull,
        int steps,
        int shots,
        JournalPlanResult? plan,
        string planFull)
    {
        StringBuilder builder = new();
        builder.Append("exported ").Append(PageText.LocalPath(mdFull, MaxShownPath));
        builder.Append(" steps=").Append(steps.ToString(CultureInfo.InvariantCulture));
        builder.Append(" shots=").Append(shots.ToString(CultureInfo.InvariantCulture));
        if (plan is null)
        {
            return new Answer(builder.ToString(), ExitCode.Ok);
        }

        int dropped = plan.EnvDropped + plan.RefusedDropped + plan.CapDropped;
        builder.Append(" dropped=").Append(dropped.ToString(CultureInfo.InvariantCulture));
        builder.Append(" plan=");
        builder.Append(plan.Steps.Count is 0 ? "none" : PageText.LocalPath(planFull, MaxShownPath));
        return new Answer(builder.ToString(), ExitCode.Ok);
    }

    // Copies the picture of every shot of the span into the directory of the shots beside
    // the record: the picture the answer names, from the out directory of the state. A
    // picture that is not there, or a copy that does not land, is skipped: the record still
    // names the shot. The number copied.
    private static int CopyShots(IReadOnlyList<ParkStep> steps, string stateDirectory, string shotsDirectory)
    {
        if (!MakeShotsDirectory(shotsDirectory))
        {
            return 0;
        }

        int copied = 0;
        string outDirectory = Path.Combine(stateDirectory, "out");
        foreach (ParkStep step in steps)
        {
            if (!string.Equals(step.Command, "shot", StringComparison.Ordinal)
                || ParkBaseline.PicturePath(step.Answer) is not { } picture)
            {
                continue;
            }

            string target = Path.Combine(shotsDirectory, Path.GetFileName(picture));
            if (ParkBaseline.Copy(picture, outDirectory, target))
            {
                copied++;
            }
        }

        return copied;
    }

    // Makes the directory of the shots for the user alone; false when it cannot be made.
    private static bool MakeShotsDirectory(string shotsDirectory)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(shotsDirectory);
                return true;
            }

            Directory.CreateDirectory(shotsDirectory, OwnerOnlyDirectory);
            File.SetUnixFileMode(shotsDirectory, OwnerOnlyDirectory);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // Writes the bytes to a new file beside the path, then renames it over the path: the
    // rename replaces whatever stands there, a link included, and never writes through it,
    // and the mode of an older file never carries over. Null when it was written; the line
    // of the reason otherwise.
    private static string? WriteNew(string full, byte[] bytes, string label)
    {
        string? temporary = null;
        try
        {
            string directory = Path.GetDirectoryName(full) ?? throw new IOException("no directory");
            temporary = Path.Combine(
                directory,
                "." + Path.GetFileName(full) + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp");
            using (FileStream stream = new(temporary, ParkFile.CreateNewOptions()))
            {
                stream.Write(bytes);

                // On the disk before the rename: a crash never leaves an empty file under
                // the name of the record.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, full, overwrite: true);
            temporary = null;
            return null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return label + " not written: " + exception.GetType().Name;
        }
        finally
        {
            Remove(temporary);
        }
    }

    // Removes the temporary file of a write that was not renamed; quietly.
    private static void Remove(string? temporary)
    {
        if (temporary is null)
        {
            return;
        }

        try
        {
            File.Delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The temporary file is the user's alone; a leftover is harmless.
        }
    }

    // The full path of a path of the command line and its directory; false when the path
    // names no file of a directory.
    private static bool TryPlace(string path, out string full, out string directory)
    {
        full = string.Empty;
        directory = string.Empty;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return false;
        }

        string? parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent))
        {
            return false;
        }

        directory = parent;
        return true;
    }

    // The line of a mark the command line does not take: a mark counts from one.
    private static string MarkLine(int mark) =>
        "bad mark: " + mark.ToString(CultureInfo.InvariantCulture);

    // A usage answer.
    private static Answer Usage(string line) => new(line, ExitCode.Usage);

    // The places of the files of an export: the record, the directory it stands in, and
    // the plan.
    private sealed record Places(string Markdown, string Directory, string Plan);
}
