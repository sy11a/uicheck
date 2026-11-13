using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// The categories a run of the parked tests covers: the screens of the command line, or every
/// category the accepted tests carry. A category passed <see cref="ParkName.IsCategory"/>, so
/// no filter operator of the test runner can get into the run; the text of a parked file is
/// never echoed.
/// </summary>
public sealed class RunTargets
{
    /// <summary>
    /// The most screens one run takes.
    /// </summary>
    public const int MaxScreens = 20;

    /// <summary>
    /// The largest parked file the scan of <c>--all</c> reads; a larger one is skipped.
    /// </summary>
    public const long MaxFileBytes = 1024 * 1024;

    // The directory of the accepted tests in the directory of the park.
    private const string ParkedName = "parked";

    // The line the writer of a parked test puts the category on, around the category.
    private const string CategoryStart = "[Category(\"";
    private const string CategoryEnd = "\")]";

    // The UTF-8 of a parked file: a malformed byte becomes a replacement mark, which no
    // category holds.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private RunTargets(IReadOnlyList<string> categories, Answer? refusal)
    {
        Categories = categories;
        Refusal = refusal;
    }

    /// <summary>
    /// The categories of the run, in order, without a duplicate; empty when refused.
    /// </summary>
    public IReadOnlyList<string> Categories { get; }

    /// <summary>
    /// The usage answer that refuses the run; null when the run has its categories.
    /// </summary>
    public Answer? Refusal { get; }

    /// <summary>
    /// The categories of <c>--screens</c>: the comma list, trimmed, the duplicates dropped
    /// (the first kept), 1 to <see cref="MaxScreens"/> items, each one the category the layer
    /// gives for it and re-checked by <see cref="ParkName.IsCategory"/>.
    /// </summary>
    /// <param name="screens">The value of <c>--screens</c>.</param>
    /// <param name="layer">The park layer of the site; null when the site has none.</param>
    /// <returns>The categories, or the usage answer that refuses them.</returns>
    public static RunTargets Screens(string? screens, IParkLayer? layer)
    {
        if (layer is null)
        {
            // The tests of a site without a layer carry the name of the site: only --all
            // finds them.
            return Refused(RunAnswer.ScreensNeedLayer);
        }

        List<string> items = [];
        foreach (string raw in (screens ?? string.Empty).Split(','))
        {
            string item = raw.Trim();
            if (!items.Contains(item, StringComparer.Ordinal))
            {
                items.Add(item);
            }
        }

        if (items.Count > MaxScreens)
        {
            return Refused(RunAnswer.TooManyScreens);
        }

        List<string> categories = [];
        foreach (string item in items)
        {
            // An empty item is a bad screen too: "A,,B" names no screen between the commas.
            string? category = item.Length is 0 ? null : layer.Category(item);
            if (!ParkName.IsCategory(category))
            {
                return Refused(RunAnswer.BadScreen(item));
            }

            if (!categories.Contains(category!, StringComparer.Ordinal))
            {
                categories.Add(category!);
            }
        }

        return new RunTargets(categories, refusal: null);
    }

    /// <summary>
    /// The categories of <c>--all</c>: every category on a line <c>[Category("...")]</c> of a
    /// file <c>parked/*.cs</c>, exactly as the writer of a parked test puts it. Only the top of
    /// <c>parked/</c> is read (never <c>pending/</c>), never a link, never a file over
    /// <see cref="MaxFileBytes"/>; the files are taken in the ordinal order of their names.
    /// </summary>
    /// <param name="parkDir">The directory of the park, already checked by <see cref="ParkDirGuard"/>.</param>
    /// <returns>The categories, or the usage answer when there is none.</returns>
    public static RunTargets All(string parkDir)
    {
        ArgumentNullException.ThrowIfNull(parkDir);

        string parked = Path.Combine(parkDir, ParkedName);
        List<string> categories = [];
        try
        {
            if (ParkFile.IsLink(parked) || !Directory.Exists(parked))
            {
                return Refused(RunAnswer.NoParkedFile);
            }

            string[] files = Directory.GetFiles(parked, "*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                foreach (string category in CategoriesOf(file))
                {
                    if (!categories.Contains(category, StringComparer.Ordinal))
                    {
                        categories.Add(category);
                    }
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be listed: the run does not guess what it holds.
            return Refused(RunAnswer.ParkDirRefused(RunAnswer.NotLookedAt));
        }

        return categories.Count is 0
            ? Refused(RunAnswer.NoParkedFile)
            : new RunTargets(categories, refusal: null);
    }

    // The categories of one parked file; none when the file is a link, empty, too large or
    // cannot be read. An empty file is skipped unread: a pipe or a device shows no length,
    // and an open of it could wait for ever.
    private static IEnumerable<string> CategoriesOf(string file)
    {
        string? text = ReadSmall(file);
        if (text is null)
        {
            yield break;
        }

        foreach (string line in text.Split('\n'))
        {
            string? category = CategoryOf(line);
            if (category is not null)
            {
                yield return category;
            }
        }
    }

    // The text of a small regular file, or null.
    private static string? ReadSmall(string file)
    {
        try
        {
            FileInfo info = new(file);
            if (ParkFile.IsLink(file) || !info.Exists || info.Length is <= 0 or > MaxFileBytes)
            {
                return null;
            }

            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buffer = new byte[MaxFileBytes + 1];
            int total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            // The file may have grown between the look and the read.
            return total > MaxFileBytes ? null : _utf8.GetString(buffer, 0, total);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // A file that cannot be read adds no category.
            return null;
        }
    }

    // The category of a line that is exactly [Category("<c>")], with an optional carriage
    // return at the end: the anchored line regex ^\[Category\("([A-Za-z0-9_.-]{1,64})"\)\]\r?$.
    private static string? CategoryOf(string line)
    {
        string body = line.EndsWith('\r') ? line[..^1] : line;
        if (!body.StartsWith(CategoryStart, StringComparison.Ordinal)
            || !body.EndsWith(CategoryEnd, StringComparison.Ordinal)
            || body.Length < CategoryStart.Length + CategoryEnd.Length)
        {
            return null;
        }

        string category = body[CategoryStart.Length..^CategoryEnd.Length];
        return ParkName.IsCategory(category) ? category : null;
    }

    // A refused run: no category, and the usage answer.
    private static RunTargets Refused(string line) => new([], new Answer(line, ExitCode.Usage));
}
