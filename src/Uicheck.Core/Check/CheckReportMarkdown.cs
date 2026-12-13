using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Check;

// The Markdown report of a check verdict: the model the text report renders, whole instead
// of cut to the cap of the block. Every section is a heading, its items are list items, and
// the picture of an item of the evidence is copied under shots/ beside the file and embedded
// under the item. Then the plan of the check file mirrored as a record (the lines the gather
// of the report built, or the one line that says the check has no plan file), and the files
// of the verdict with their SHA-256. A picture that is not there, or a copy that does not
// land, is skipped: the report still names and embeds the shot, the way the export does.
internal static class CheckReportMarkdown
{
    // The number of characters a path of the report may show.
    private const int MaxShownPath = 4096;

    // The title of the section whose items carry a picture.
    private const string EvidenceTitle = "evidence:";

    // The mode of the directory of the shots: the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The UTF-8 of a report: no byte order mark.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // The files of the verdict with their SHA-256: the verdict itself with the hash of the
    // bytes the report read, and the check file and the result of every attempt as the
    // verdict names them.
    internal sealed record Files(
        string Verdict,
        string VerdictSha256,
        string? CheckFile,
        string? CheckSha256,
        IReadOnlyList<CheckReportMarkdown.Files.Result> Results)
    {
        // The result file of one attempt: its number, its path and its hash as the verdict
        // names them; null when the attempt wrote none.
        internal sealed record Result(int Attempt, string? Path, string? Sha256);
    }

    // Renders the report of a verdict: the head as the title, then every section of the
    // model as a heading with its items, then the plan of the check and the files with
    // their hashes.
    internal static string Render(CheckReportModel model, IReadOnlyList<string>? reproduce, Files files)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(files);

        StringBuilder builder = new();
        builder.Append("# ").Append(model.Head).Append("\n\n");
        foreach (CheckReportModel.Section section in model.Sections)
        {
            bool pictures = string.Equals(section.Title, EvidenceTitle, StringComparison.Ordinal);
            builder.Append("## ").Append(section.Title).Append("\n\n");
            int index = 0;
            foreach (string item in section.Items)
            {
                builder.Append("- ").Append(item.StartsWith("  ", StringComparison.Ordinal) ? item[2..] : item).Append('\n');
                if (pictures && index < model.Pictures.Count && model.Pictures[index] is { } picture)
                {
                    string name = Path.GetFileName(picture);
                    builder.Append("  ![").Append(Path.GetFileNameWithoutExtension(name))
                        .Append("](shots/").Append(name).Append(")\n");
                }

                index++;
            }

            builder.Append('\n');
        }

        if (reproduce is null)
        {
            builder.Append(CheckContract.MdNoPlanFile).Append("\n\n");
        }
        else
        {
            builder.Append("## reproduce:\n\n");
            foreach (string step in reproduce)
            {
                builder.Append("- ").Append(step).Append('\n');
            }

            builder.Append('\n');
        }

        builder.Append("## files:\n\n");
        builder.Append(Line("verdict", files.Verdict, files.VerdictSha256));
        builder.Append(Line("check", files.CheckFile, files.CheckSha256));
        foreach (Files.Result result in files.Results)
        {
            builder.Append(Line("result a" + result.Attempt.ToString(CultureInfo.InvariantCulture), result.Path, result.Sha256));
        }

        return builder.ToString();
    }

    // One line of the files: the kind and the path, then the hash when a path has one to go
    // with it; "-" for a file the verdict names no path of.
    private static string Line(string kind, string? path, string? sha256)
    {
        StringBuilder builder = new();
        builder.Append("- ").Append(kind).Append(' ');
        if (path is not { } shown)
        {
            builder.Append("-\n");
            return builder.ToString();
        }

        builder.Append(PageText.LocalPath(shown, MaxShownPath));
        if (sha256 is { } hash)
        {
            builder.Append(" sha256=").Append(hash);
        }

        builder.Append('\n');
        return builder.ToString();
    }

    // Copies the picture of every shot of the evidence into the directory of the shots beside
    // the report: the picture the verdict names, from the results of the checks of the state.
    // A picture that is not there, or a copy that does not land, is skipped. The number copied.
    internal static int CopyShots(CheckReportModel model, string stateDirectory, string shotsDirectory)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (!MakeShotsDirectory(shotsDirectory))
        {
            return 0;
        }

        int copied = 0;
        string results = Path.Combine(stateDirectory, "checks", "results");
        foreach (string? picture in model.Pictures)
        {
            if (picture is not { } shot)
            {
                continue;
            }

            string target = Path.Combine(shotsDirectory, Path.GetFileName(shot));
            if (ParkBaseline.Copy(shot, results, target))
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

    // Writes the text of a report to a new file beside the path, then renames it over the
    // path: the rename replaces whatever stands there, a link included, and never writes
    // through it, and the mode of an older file never carries over. Null when it was
    // written; the kind of the failure otherwise.
    internal static string? Write(string full, string text)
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
                stream.Write(_utf8.GetBytes(text));

                // On the disk before the rename: a crash never leaves an empty file under
                // the name of the report.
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
            return exception.GetType().Name;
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
    internal static bool TryPlace(string path, out string full, out string directory)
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
}
