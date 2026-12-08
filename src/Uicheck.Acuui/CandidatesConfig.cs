using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

/// <summary>
/// The candidates of a site as the client reads and edits them: the base table that ships with
/// the layer and the overlay of the site (<c>&lt;site&gt;.candidates.json</c> in the config
/// directory of the user), merged by the rules of the table and never filtered by the build of
/// a page. The overlay is read fresh for every call and never kept across calls. A file of the
/// overlay that cannot be read or does not load refuses every call with the line of the reader,
/// and every write is read back through the reader of a candidates file — the one authority of
/// the schema — before it is saved, so a file the reader refuses stays as it is and the refusal
/// is the answer.
/// </summary>
public sealed class CandidatesConfig
{
    // The names of the capabilities of the table, in the order the base carries them: the array
    // is explicit, as a set of names guarantees no order.
    private static readonly string[] _capabilities =
    [
        Candidates.ScreenReady,
        Candidates.DashboardReady,
        Candidates.Widgets,
        Candidates.WidgetContent,
        Candidates.Grids,
        Candidates.Loading,
        Candidates.Empty,
        Candidates.Counter,
        Candidates.Tabs,
    ];

    // The count of the writes of the overlay of every site of the process: part of the name of
    // the temporary file a write makes, so two writes never share one.
    private static long _writes;

    // The environment of the process the config directory of the user is read out of, and the
    // name of the site the overlay belongs to.
    private readonly IUserEnvironment _environment;
    private readonly string _site;

    /// <summary>
    /// Initializes the candidates of a site.
    /// </summary>
    /// <param name="environment">The environment of the process: the config directory of the user is read out of it.</param>
    /// <param name="site">The name of the site, as the profile of the site carries it.</param>
    public CandidatesConfig(IUserEnvironment environment, string site)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(site);
        _environment = environment;
        _site = site;
    }

    /// <summary>
    /// The names of the capabilities of the table: the names the base carries, in its order.
    /// </summary>
    public static IReadOnlyList<string> Capabilities => _capabilities;

    /// <summary>
    /// The capabilities as one answer: the names of the base, comma-space separated. The overlay
    /// of the site is read, so a file that does not load refuses this answer too.
    /// </summary>
    /// <returns>The answer <c>candidates capabilities &lt;n&gt;: &lt;name&gt;, ...</c>; for a file that
    /// does not load, its line of refusal with the code of a wrong command line.</returns>
    public Answer List()
    {
        try
        {
            _ = ReadOverlay();
            return new Answer(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"candidates capabilities {_capabilities.Length}: {string.Join(", ", _capabilities)}"),
                ExitCode.Ok);
        }
        catch (CandidatesException refused)
        {
            return Refused(refused);
        }
    }

    /// <summary>
    /// The rows of one capability, in the order of the merge: a row of the overlay whose id
    /// names a row of the base takes its place, a row with an id of its own is added at the end.
    /// </summary>
    /// <param name="capability">The name of the capability.</param>
    /// <returns>The rows with the origin each stands from; null when the name is no capability of the table.</returns>
    /// <exception cref="CandidatesException">The overlay of the site does not load.</exception>
    public IReadOnlyList<CandidateOriginRow>? Rows(string capability) => Rows(capability, ReadOverlay());

    // The rows of one capability out of one read of the overlay: the merge rule of the table
    // (Candidates.OverRows) puts the rows in their order, and the origin of a row is the overlay
    // when the row object of the merge is one the overlay carries.
    private static IReadOnlyList<CandidateOriginRow>? Rows(
        string capability, IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        if (!Candidates.Names.Contains(capability))
        {
            return null;
        }

        CandidateCapability? over = overlay.GetValueOrDefault(capability);
        CandidateCapability baseCapability = Candidates.Base.Capabilities.TryGetValue(capability, out CandidateCapability? baseFound)
            ? baseFound
            : new CandidateCapability(capability, []);
        List<CandidateOriginRow> rows = [];
        foreach (CandidateRow row in Candidates.OverRows(baseCapability.Rows, over?.Rows ?? []))
        {
            bool fromOverlay = over?.Rows.Any(candidate => ReferenceEquals(candidate, row)) is true;
            rows.Add(new CandidateOriginRow(row, fromOverlay ? CandidateOrigin.Overlay : CandidateOrigin.Base));
        }

        return rows;
    }

    /// <summary>
    /// One row after the merge, with the origin it stands from: the row the overlay carries for
    /// an id is the row the merge carries for it.
    /// </summary>
    /// <param name="capability">The name of the capability.</param>
    /// <param name="id">The id of the row.</param>
    /// <returns>The row; null when the merge carries none under this id.</returns>
    /// <exception cref="CandidatesException">The overlay of the site does not load.</exception>
    public CandidateOriginRow? Row(string capability, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Row(capability, id, ReadOverlay());
    }

    // One row of the merge, out of one read of the overlay.
    private static CandidateOriginRow? Row(
        string capability, string id, IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        return Rows(capability, overlay)?.FirstOrDefault(
            found => string.Equals(found.Row.Id, id, StringComparison.Ordinal));
    }

    /// <summary>
    /// The rows of one capability as one answer, in the order of the merge.
    /// </summary>
    /// <param name="capability">The name of the capability.</param>
    /// <returns>The answer <c>candidates rows &lt;capability&gt; &lt;n&gt;: &lt;id&gt; (base|overlay), ...</c>, or
    /// <c>candidates rows none: &lt;capability&gt;</c> when the merge carries no rows of it; for a file that
    /// does not load, its line of refusal with the code of a wrong command line.</returns>
    /// <exception cref="ArgumentException">The name is no capability of the table.</exception>
    public Answer List(string capability)
    {
        RequireCapability(capability);
        try
        {
            IReadOnlyList<CandidateOriginRow> rows = Rows(capability)!;
            return rows.Count is 0
                ? new Answer("candidates rows none: " + capability, ExitCode.Ok)
                : new Answer(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"candidates rows {capability} {rows.Count}: "
                            + $"{string.Join(", ", rows.Select(found => OriginLine(found)))}"),
                    ExitCode.Ok);
        }
        catch (CandidatesException refused)
        {
            return Refused(refused);
        }
    }

    /// <summary>
    /// One row of the table as one answer.
    /// </summary>
    /// <param name="capability">The name of the capability.</param>
    /// <param name="id">The id of the row.</param>
    /// <returns>The answer <c>candidates row &lt;capability&gt; &lt;id&gt;: &lt;payload&gt; (&lt;origin&gt;)</c>; for an id the
    /// merge carries nowhere, the answer <c>no candidates row: ...</c> with the code of a check that found nothing; for a
    /// file that does not load, its line of refusal with the code of a wrong command line.</returns>
    /// <exception cref="ArgumentException">The name is no capability of the table.</exception>
    public Answer Get(string capability, string id)
    {
        RequireCapability(capability);
        try
        {
            return Row(capability, id) is not { } found
                ? new Answer(NoRow(capability, id), ExitCode.CheckFalse)
                : new Answer("candidates row " + capability + " " + id + ": " + PayloadLine(found), ExitCode.Ok);
        }
        catch (CandidatesException refused)
        {
            return Refused(refused);
        }
    }

    /// <summary>
    /// Adds one row to the overlay of the site: a missing overlay file is created, and an id the
    /// merge carries already — in the base or in the overlay — is refused. A row the overlay
    /// does not carry is added at the end of the rows of its capability.
    /// </summary>
    /// <param name="capability">The name of the capability the row belongs to.</param>
    /// <param name="row">The row, with its payload and its builds.</param>
    /// <returns>The answer of the add; for an id the merge carries already, the answer that says so
    /// with the code of a wrong command line; for a file that does not load, or one the reader refuses as a
    /// whole, its line of refusal with the code of a wrong command line; for a user with no home directory,
    /// the line that says so with the code of a wrong command line too — not the code of a site that is not
    /// available, which the client answers for the environment cases before it calls here.</returns>
    /// <exception cref="ArgumentException">The name is no capability of the table.</exception>
    public Answer Add(string capability, CandidateRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        RequireCapability(capability);
        try
        {
            IReadOnlyDictionary<string, CandidateCapability> overlay = ReadOverlay();
            if (Row(capability, row.Id, overlay) is not null)
            {
                return new Answer(Exists(capability, row.Id), ExitCode.Usage);
            }

            Write(capability, row, overlay);
            return new Answer("candidates row added: " + capability + " " + row.Id, ExitCode.Ok);
        }
        catch (CandidatesException refused)
        {
            return Refused(refused);
        }
    }

    /// <summary>
    /// Patches one row in the overlay of the site: the patch replaces the payload and the builds
    /// of the row, and a row that lives in the base is written into the overlay, where the merge
    /// takes it in the place of the base row. An id the merge carries nowhere is refused.
    /// </summary>
    /// <param name="capability">The name of the capability the row belongs to.</param>
    /// <param name="row">The row, with its payload and its builds.</param>
    /// <returns>The answer of the patch; for an id the merge carries nowhere, the answer that says so
    /// with the code of a check that found nothing; for a file that does not load, or one the reader refuses as
    /// a whole, its line of refusal with the code of a wrong command line; for a user with no home directory,
    /// the line that says so with the code of a wrong command line too — not the code of a site that is not
    /// available, which the client answers for the environment cases before it calls here.</returns>
    /// <exception cref="ArgumentException">The name is no capability of the table.</exception>
    public Answer Patch(string capability, CandidateRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        RequireCapability(capability);
        try
        {
            IReadOnlyDictionary<string, CandidateCapability> overlay = ReadOverlay();
            if (Row(capability, row.Id, overlay) is null)
            {
                return new Answer(NoRow(capability, row.Id), ExitCode.CheckFalse);
            }

            Write(capability, row, overlay);
            return new Answer("candidates row patched: " + capability + " " + row.Id, ExitCode.Ok);
        }
        catch (CandidatesException refused)
        {
            return Refused(refused);
        }
    }

    // The answer of a file of the overlay that does not load: its line of refusal, with the
    // code of a wrong command line, as every command that reads the file is refused.
    private static Answer Refused(CandidatesException refused) => new(refused.Message, ExitCode.Usage);

    // The line of a merge that carries no row under an id.
    private static string NoRow(string capability, string id) => "no candidates row: " + capability + " " + id;

    // The line of an add of an id the merge carries already.
    private static string Exists(string capability, string id) =>
        "candidates row exists: " + capability + " " + id + " (patch it)";

    // The line of a row: the payload with its kind, the builds it holds for, and the origin the
    // merged row comes from.
    private static string PayloadLine(CandidateOriginRow found)
    {
        CandidateRow row = found.Row;
        return (row.IsPrefix ? "prefix " : "selector ") + row.Value + " "
            + (row.Builds is { } builds ? "builds " + string.Join(',', builds) : "every build")
            + " (" + OriginWord(found.Origin) + ")";
    }

    // The line of one row of a list: the id, and the origin the merged row comes from.
    private static string OriginLine(CandidateOriginRow found) =>
        found.Row.Id + " (" + OriginWord(found.Origin) + ")";

    // The word of an origin, as the answers carry it.
    private static string OriginWord(CandidateOrigin origin) =>
        origin is CandidateOrigin.Overlay ? "overlay" : "base";

    // The guard of a capability name: a name the table does not carry is a caller error, as the
    // command line of the client refuses it before it calls.
    private static void RequireCapability(string capability)
    {
        if (_capabilities.Contains(capability, StringComparer.Ordinal))
        {
            return;
        }

        throw new ArgumentException("unknown capability: " + capability, nameof(capability));
    }

    // The rows of the overlay of the site, read fresh; an empty table when there is no file of
    // the overlay yet. A file that cannot be read or does not load refuses with its line.
    private IReadOnlyDictionary<string, CandidateCapability> ReadOverlay()
    {
        string? path = OverlayPath();
        return path is not null && File.Exists(path)
            ? Candidates.ReadOverlay(path)
            : new Dictionary<string, CandidateCapability>(StringComparer.Ordinal);
    }

    // The file of the overlay of the site; null when the user has no config directory.
    private string? OverlayPath()
    {
        string? directory = SitePaths.ConfigDirectory(_environment);
        return directory is null ? null : Path.Combine(directory, _site + Candidates.OverlaySuffix);
    }

    // Writes one row into the overlay of the site: the rows the overlay carries stay in their
    // order, the row takes the place of the row of its id when the overlay carries one, and a
    // row of an id the overlay does not carry is added at the end — the merge then takes it in
    // the place of a row of the base of the same id. A file that is not there is created. The
    // overlay is the one read of the call, which the check of the row ran against too: the
    // write reads the file no second time.
    private void Write(
        string capability,
        CandidateRow row,
        IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        string? path = OverlayPath() ?? throw new CandidatesException(SitePaths.NoHomeDirectory);
        List<CandidateRow> rows = overlay.TryGetValue(capability, out CandidateCapability? found) ? [.. found.Rows] : [];
        int index = rows.FindIndex(candidate => string.Equals(candidate.Id, row.Id, StringComparison.Ordinal));
        if (index >= 0)
        {
            rows[index] = row;
        }
        else
        {
            rows.Add(row);
        }

        Save(path, capability, rows, overlay);
    }

    // Validates the whole resulting file by reading it back through the reader — a refusal
    // leaves the file as it is and is the answer — and saves it.
    private static void Save(
        string path,
        string capability,
        IReadOnlyList<CandidateRow> rows,
        IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        byte[] bytes = Serialize(capability, rows, overlay);
        _ = CandidatesReader.Read(Path.GetFileName(path), bytes);
        WriteAtomically(path, bytes);
    }

    // The bytes of the overlay in the shape of the reader: pretty-printed, the properties of
    // every object in the order the reader knows them, the capabilities in the order of the
    // base. A comment or a trailing comma of a hand-edited file is dropped here.
    private static byte[] Serialize(
        string capability,
        IReadOnlyList<CandidateRow> rows,
        IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        using MemoryStream stream = new();
        using Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString(CandidatesReader.FileContractProperty, CandidatesReader.Contract);
        writer.WriteStartObject(CandidatesReader.FileCapabilitiesProperty);
        foreach (string name in _capabilities)
        {
            if (name != capability && !overlay.ContainsKey(name))
            {
                continue;
            }

            writer.WriteStartObject(name);
            writer.WriteStartArray(CandidatesReader.CapabilityRowsProperty);
            foreach (CandidateRow row in name == capability ? rows : overlay[name].Rows)
            {
                WriteRow(writer, row);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.Flush();
        return stream.ToArray();
    }

    // One row: its id, its builds when it carries some, and one payload of the kind it takes.
    private static void WriteRow(Utf8JsonWriter writer, CandidateRow row)
    {
        writer.WriteStartObject();
        writer.WriteString(CandidatesReader.RowIdProperty, row.Id);
        if (row.Builds is { } builds)
        {
            writer.WriteStartArray(CandidatesReader.RowBuildsProperty);
            foreach (string build in builds)
            {
                writer.WriteStringValue(build);
            }

            writer.WriteEndArray();
        }

        writer.WriteString(
            row.IsPrefix ? CandidatesReader.RowPrefixProperty : CandidatesReader.RowSelectorProperty,
            row.Value);
        writer.WriteEndObject();
    }

    // The write itself: a temporary file in the same directory, then a move that takes the place
    // of the old file, so a reader of the file never sees half of it.
    private static void WriteAtomically(string path, byte[] bytes)
    {
        string fileName = Path.GetFileName(path);
        string temporary = Path.Combine(
            Path.GetDirectoryName(path)!,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{fileName}.tmp-{TimeProvider.System.GetTimestamp()}-{Interlocked.Increment(ref _writes)}"));
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            throw new CandidatesException(fileName + ": the file could not be written");
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A leftover of a failed move: the next write makes a new temporary file.
            }
        }
    }
}
