using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Park;

/// <summary>
/// The park command (decision 0002 B8): the selected steps of a journal become a parked
/// test in <c>parked/pending/</c> of the directory of the park. Everything is checked before
/// anything is written; one test file and the baselines of the marked shots are the only
/// files it writes, each made new.
/// </summary>
public static class ParkCommand
{
    // The number of characters a path of the park may show in an answer.
    private const int MaxShownPath = 4096;

    /// <summary>
    /// Runs the park command.
    /// </summary>
    /// <param name="arguments">The arguments of the command.</param>
    /// <returns>The answer: one line and the exit code.</returns>
    public static Answer Run(ParkArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (string.IsNullOrEmpty(arguments.ParkDir))
        {
            return Usage("no parkDir for site " + Site(arguments.Site));
        }

        if (!ParkName.IsValid(arguments.Name))
        {
            return Usage(ParkName.BadName);
        }

        JournalResult journal = JournalReader.Read(arguments.JournalPath);
        if (journal.Steps is not { } steps)
        {
            return Usage(JournalError(journal.Error, arguments.Journal));
        }

        IReadOnlyList<ParkStep>? selected = Select(steps, arguments.Steps);
        if (selected is null)
        {
            return Usage("bad steps: " + PageText.Path(arguments.Steps));
        }

        string category = ParkName.Category(arguments.Layer, selected, arguments.Site);
        ParkRequest request = new(
            arguments.Site,
            arguments.Name,
            selected,
            arguments.TreeAsserts,
            arguments.ShotAsserts,
            category,
            arguments.Version,
            steps);
        ParkResult result = ParkedTestWriter.Write(request);
        if (result.Error is { } error)
        {
            return Usage(error);
        }

        return Place(arguments, request, result);
    }

    // Puts the test and its baselines in the directory of the park.
    private static Answer Place(ParkArguments arguments, ParkRequest request, ParkResult result)
    {
        string parkDir = arguments.ParkDir!;
        string stateDirectory = new HostPaths(arguments.StateDirectory, arguments.Site).StateDirectory;
        ParkDirCheck check = ParkDirGuard.Check(parkDir, stateDirectory, arguments.Owner);
        if (check.Refusal is { } refusal)
        {
            // The path the refusal is about: the ancestor others can change, else parkDir.
            return Usage("parkDir refused: " + refusal + ": " + PageText.LocalPath(check.RefusedPath ?? parkDir, MaxShownPath));
        }

        // A file of the test or a baseline left from an earlier park would bind the new test
        // to it: nothing is written while either directory holds one.
        if (ParkDirGuard.StaleEntry(check.Accepted!, arguments.Name) is { } accepted)
        {
            return Usage("exists: parked/" + PageText.LocalPath(accepted, MaxShownPath));
        }

        if (ParkDirGuard.StaleEntry(check.Pending!, arguments.Name) is { } pending)
        {
            return Usage("exists: parked/pending/" + PageText.LocalPath(pending, MaxShownPath));
        }

        string fileName = arguments.Name + ".cs";
        string target = Path.Combine(check.Pending!, fileName);
        if (!ParkFile.TryWriteNew(target, result.Source!))
        {
            return Usage("exists: parked/pending/" + fileName);
        }

        if (!WrittenInside(parkDir, target))
        {
            return Swapped(check.Pending!);
        }

        int? baselines = CopyBaselines(request, Path.Combine(stateDirectory, "out"), parkDir, check.Pending!);
        if (baselines is null)
        {
            return Swapped(check.Pending!);
        }

        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"parked {PageText.LocalPath(target, MaxShownPath)} steps={result.Replayed} asserts={result.Asserts}"
            + $" skipped={result.Skipped} baselines={baselines} category={ShownCategory(request)}"
            + $" repo={check.Repository}");
        return new Answer(line, ExitCode.Ok);
    }

    // Copies the picture of each marked shot step beside the test; the number copied, or
    // null when a copy did not land inside the directory of the park.
    private static int? CopyBaselines(ParkRequest request, string outDirectory, string parkDir, string pending)
    {
        int copied = 0;
        foreach (int number in request.ShotAsserts)
        {
            ParkStep step = request.Steps.First(candidate => candidate.Number == number);
            string target = Path.Combine(
                pending,
                request.Name + "." + BaselineCall.BaselineName(number) + ".verified.png");
            if (!ParkBaseline.Copy(ParkBaseline.PicturePath(step.Answer), outDirectory, target))
            {
                continue;
            }

            if (!WrittenInside(parkDir, target))
            {
                return null;
            }

            copied++;
        }

        return copied;
    }

    // Looks once more at the file just written: the way to it must hold no link and it
    // must lie inside the directory of the park. On a mismatch the file is deleted.
    private static bool WrittenInside(string parkDir, string file)
    {
        if (ParkDirGuard.IsWrittenInside(parkDir, file))
        {
            return true;
        }

        File.Delete(file);
        return false;
    }

    // The answer when a directory of the park was swapped for a link after the look.
    private static Answer Swapped(string pending) =>
        Usage("parkDir refused: parked is a symbolic link: " + PageText.LocalPath(pending, MaxShownPath));

    // The steps of the range: every step when no range was given. Null when the range is
    // not "a-b" with 1 <= a <= b <= the number of the steps.
    private static IReadOnlyList<ParkStep>? Select(IReadOnlyList<ParkStep> steps, string? range)
    {
        if (range is null)
        {
            return steps;
        }

        string[] parts = range.Split('-');
        if (parts.Length is not 2 || Number(parts[0]) is not { } first || Number(parts[1]) is not { } last ||
            first < 1 || first > last || last > steps.Count)
        {
            return null;
        }

        return steps.Where(step => step.Number >= first && step.Number <= last).ToArray();
    }

    // A whole number of plain digits; null when the text is none.
    private static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;

    // The line of a journal that did not load: a missing journal shows the argument of the
    // command line as a path.
    private static string JournalError(string? error, string journal)
    {
        const string NoJournal = "no journal: ";
        return error?.StartsWith(NoJournal, StringComparison.Ordinal) is not false
            ? NoJournal + PageText.LocalPath(journal, MaxShownPath)
            : error;
    }

    // The category as the answer shows it: the one the writer used.
    private static string ShownCategory(ParkRequest request) =>
        ParkName.IsCategory(request.Category) ? request.Category : request.Site;

    // The name of the site as an answer may show it.
    private static string Site(string site) => Sites.SiteName.IsValid(site) ? site : string.Empty;

    // A usage answer.
    private static Answer Usage(string line) => new(line, ExitCode.Usage);
}
