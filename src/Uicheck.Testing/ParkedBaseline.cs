using System.Text;
using Uicheck.Core.Park;
using Uicheck.Core.Shots;

namespace Uicheck.Testing;

// The baseline of a marked tree or shot step of a parked test: the verified file beside the
// source file of the test, named <Name>.<baseline>, and the received file the run writes
// beside it (decision 0002 B11). No line of it holds a directory or the text of an
// exception; neither file is ever followed through a link.
internal sealed class ParkedBaseline
{
    // The line of a source file that gives no directory.
    private const string NoDirectory = "no baseline directory";

    // The longest name of the type of a parked test.
    private const int MaxTypeName = 64;

    // The most digits of the number of a step.
    private const int MaxStepDigits = 9;

    // The prefix of the name of a baseline.
    private const string StepPrefix = "step";

    // The largest tree baseline that is read.
    private const long MaxTextBytes = 1024L * 1024;

    // The byte order mark a verified text may start with, as one UTF-16 unit.
    private const char ByteOrderMark = (char)0xFEFF;

    // The UTF-8 of a received file: no byte order mark.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // The UTF-8 of a baseline: a byte that is not UTF-8 makes the baseline bad.
    private static readonly UTF8Encoding _strictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _verified;
    private readonly string _received;

    private ParkedBaseline(string directory, string stem, string kind, string extension)
    {
        Stem = stem;
        VerifiedName = stem + kind + ".verified" + extension;
        ReceivedName = stem + kind + ".received" + extension;
        _verified = Unlinked(directory, VerifiedName);
        _received = Unlinked(directory, ReceivedName);
    }

    // The name of the baseline: <Name>.<baseline>.
    internal string Stem { get; }

    // The file name of the verified file.
    internal string VerifiedName { get; }

    // The file name of the received file.
    internal string ReceivedName { get; }

    // The line of a step without a verified file.
    internal string NoBaseline => "no baseline: " + VerifiedName + " (accept " + ReceivedName + ")";

    // The baseline of a step of the test of that type, beside its source file; a name or a
    // source file that does not fit fails the test.
    internal static ParkedBaseline Of(string typeName, string baseline, string sourceFile, string kind, string extension)
    {
        if (!IsBaselineName(baseline) || !IsTypeName(typeName))
        {
            throw ParkedSite.Failed("bad baseline name");
        }

        if (string.IsNullOrEmpty(sourceFile) || !Path.IsPathFullyQualified(sourceFile))
        {
            throw ParkedSite.Failed(NoDirectory);
        }

        string? directory = Path.GetDirectoryName(sourceFile);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory) || !IsOwnDirectory(directory))
        {
            throw ParkedSite.Failed(NoDirectory);
        }

        return new ParkedBaseline(directory, typeName + "." + baseline, kind, extension);
    }

    // Tells whether the verified file is there.
    internal bool HasVerified()
    {
        return Io(VerifiedName, () =>
        {
            NoLink(_verified, VerifiedName);
            return File.Exists(_verified);
        });
    }

    // The text of the verified file: UTF-8, a regular file of at most 1 MB.
    internal string ReadVerifiedText()
    {
        return Io(VerifiedName, () =>
        {
            // A link swapped in after the look of the construction is not followed.
            NoLink(_verified, VerifiedName);
            return ReadText(_verified);
        }) ?? throw ParkedSite.Failed("bad baseline: " + VerifiedName);
    }

    // Writes the received file, in place of an older one of the name.
    internal void WriteReceived(byte[] bytes) => Io(ReceivedName, () => WriteReplacing(_received, bytes));

    // Writes the received text, in place of an older one of the name: a text larger than a
    // baseline may be is not written, and the older file is gone before the size is looked
    // at, so that it never passes for the received text of this run.
    internal void WriteReceived(string text)
    {
        DeleteReceived();
        byte[] bytes = _utf8.GetBytes(text);
        if (bytes.LongLength > MaxTextBytes)
        {
            throw ParkedSite.Failed("baseline io failed: " + ReceivedName);
        }

        WriteReceived(bytes);
    }

    // Deletes the received file of an older run.
    internal void DeleteReceived() => Io(ReceivedName, () => File.Delete(_received));

    // The line of the difference of the received picture from the verified one; null when
    // the two are the same.
    internal string? ShotDifference()
    {
        ShotDiffResult result = Io(VerifiedName, () =>
        {
            // A link swapped in after the look of the construction is not followed.
            NoLink(_verified, VerifiedName);
            NoLink(_received, ReceivedName);
            return ShotDiff.Compare(_verified, _received, tolerance: 0);
        });
        return result.Kind is ShotDiffKind.Same ? null : ShotDiff.Format(result) + " baseline=" + Stem;
    }

    // The name of a baseline: step<n>, one to nine digits.
    private static bool IsBaselineName(string? baseline)
    {
        if (baseline?.StartsWith(StepPrefix, StringComparison.Ordinal) is not true)
        {
            return false;
        }

        int digits = baseline.Length - StepPrefix.Length;
        return digits is >= 1 and <= MaxStepDigits && baseline.AsSpan(StepPrefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    // The simple name of the type of a parked test: an ASCII capital, then letters and digits.
    private static bool IsTypeName(string name)
    {
        if (name.Length is 0 or > MaxTypeName || !char.IsAsciiLetterUpper(name[0]))
        {
            return false;
        }

        foreach (char letter in name)
        {
            if (!char.IsAsciiLetterOrDigit(letter))
            {
                return false;
            }
        }

        return true;
    }

    // The path of a baseline file that is not a link.
    private static string Unlinked(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        Io(fileName, () => NoLink(path, fileName));
        return path;
    }

    // Fails the test when the baseline file is a link.
    private static void NoLink(string path, string fileName)
    {
        if (!ParkFile.IsLink(path))
        {
            return;
        }

        throw ParkedSite.Failed("bad baseline: " + fileName);
    }

    // Tells whether the directory of the baselines is no link and, on Unix, belongs to the
    // user that runs now, by the rule of the directory of the park.
    private static bool IsOwnDirectory(string directory)
    {
        try
        {
            return !ParkFile.IsLink(directory) && ParkDirGuard.BelongsToUser(directory, owner: null);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory could not be looked at: it is not ours to read from.
            return false;
        }
    }

    // The text of a file: null when it is no regular file, is too large or is not UTF-8.
    private static string? ReadText(string path)
    {
        FileInfo info = new(path);
        if (!info.Exists || info.Length > MaxTextBytes)
        {
            return null;
        }

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxTextBytes)
        {
            return null;
        }

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            // A byte order mark in front is no text of the baseline.
            string text = _strictUtf8.GetString(bytes);
            return text.StartsWith(ByteOrderMark) ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    // Replaces an older file of the name with a new one: the new file is made new, so it
    // is never written through a link that came in between.
    private static void WriteReplacing(string path, byte[] bytes)
    {
        File.Delete(path);
        using FileStream stream = new(path, ParkFile.CreateNewOptions());
        stream.Write(bytes);
    }

    // Runs file work: a failure fails the test with the name of the file, never with the
    // text of the exception or a directory.
    private static void Io(string fileName, Action work)
    {
        _ = Io(fileName, () =>
        {
            work();
            return true;
        });
    }

    // Runs file work with a result.
    private static T Io<T>(string fileName, Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            throw ParkedSite.Failed("baseline io failed: " + fileName);
        }
    }
}
