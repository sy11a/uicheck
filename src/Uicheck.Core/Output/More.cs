using System.Globalization;
using System.Text;

namespace Uicheck.Core.Output;

/// <summary>
/// Reads back the answer that spilled to the out directory of the session
/// (decision 0002 B2).
/// </summary>
public static class More
{
    // The room the tail of a cut answer takes in the cap.
    private const int CutReserve = 200;

    /// <summary>
    /// Reads the lines of a spilled answer, from the given line on.
    /// </summary>
    /// <param name="outDirectory">The out directory of the session.</param>
    /// <param name="seq">The number of the spill.</param>
    /// <param name="from">The first line to read.</param>
    /// <param name="cap">The number of characters the answer may hold.</param>
    /// <param name="take">The number of lines to read.</param>
    /// <returns>
    /// The answer: the lines that were read, or <see cref="ExitCode.Unavailable"/> when there is
    /// no spill with that number.
    /// </returns>
    public static Answer Read(string outDirectory, int seq, int from, int cap = 8000, int take = 50)
    {
        ArgumentNullException.ThrowIfNull(outDirectory);

        string? path = Find(outDirectory, seq);
        if (path is null)
        {
            return new Answer(
                string.Create(CultureInfo.InvariantCulture, $"no output {seq}"),
                ExitCode.Unavailable);
        }

        string[] lines = File.ReadAllLines(path);
        int total = lines.Length;
        int start = Math.Max(from, 0);
        if (start >= total || take <= 0)
        {
            return new Answer(
                string.Create(CultureInfo.InvariantCulture, $"{seq} lines: none after {total}"),
                ExitCode.Ok);
        }

        int end = Math.Min(start + take, total) - 1;
        StringBuilder builder = new();
        for (int index = start; index <= end; index++)
        {
            if (index > start)
            {
                builder.Append("; ");
            }

            builder.Append(lines[index]);
        }

        string body = builder.ToString();
        string prefix = string.Create(CultureInfo.InvariantCulture, $"{seq} lines {start}-{end} of {total}: ");
        string line = prefix + body;
        if (line.Length > cap)
        {
            string head = line[..Math.Max(cap - CutReserve, 0)];
            line = head + " … (truncated)";
            if (line.Length > cap)
            {
                line = line[..cap];
            }
        }

        return new Answer(line, ExitCode.Ok);
    }

    // The file of the spill with that number.
    private static string? Find(string outDirectory, int seq)
    {
        if (!Directory.Exists(outDirectory))
        {
            return null;
        }

        string pattern = string.Create(CultureInfo.InvariantCulture, $"{seq:D4}-*.txt");
        foreach (string file in Directory.EnumerateFiles(outDirectory, pattern, SearchOption.TopDirectoryOnly))
        {
            return file;
        }

        return null;
    }
}
