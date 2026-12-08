using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

// The reader of a candidates file: the base the layer ships, or the overlay of a site. The file
// is strict: a property or a capability that the reader does not know is an error, so that a
// name that is wrong does not pass unnoticed. The line of an error carries the name of the file,
// the reason and the line it is on, as the reader of the sites writes its refusals; it never
// carries the content of the file.
internal static class CandidatesReader
{
    // The contract the files carry.
    public const string Contract = "uicheck-candidates/1";

    // The longest id of a row, and the longest selector, prefix and build prefix.
    internal const int MaxIdLength = 64;
    internal const int MaxSelectorLength = 256;
    internal const int MaxPrefixLength = 64;

    /// <summary>
    /// Reads a candidates file: the capability of each name, the rows of each capability. The
    /// caller strips the mark of the byte order first: a mark is not JSON, and the reader
    /// refuses it. Comments and trailing commas the reader takes, as the file of the sites does.
    /// </summary>
    /// <param name="fileName">The name of the file, as the refusal names it.</param>
    /// <param name="bytes">The bytes of the file.</param>
    /// <returns>The capabilities of the file.</returns>
    /// <exception cref="CandidatesException">The file does not load; the message names the file, the reason and the line.</exception>
    public static IReadOnlyDictionary<string, CandidateCapability> Read(string fileName, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(bytes);
        return new Reader(fileName, bytes).ReadFile();
    }

    // One file in the reading. The reader of the JSON is a ref struct, so the reading is one too.
    private ref struct Reader(string fileName, byte[] bytes)
    {
        // The reader of the JSON. Not a readonly field: the read of a token moves it, and a
        // readonly field of a ref struct would move a copy of it instead.
        private Utf8JsonReader _reader = new(
            bytes,
            new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

        private readonly string _fileName = fileName;
        private readonly byte[] _bytes = bytes;

        // The place in the file of the last token that was read.
        private long _lastOffset;

        // The file: the contract and the capabilities, and nothing after them.
        public IReadOnlyDictionary<string, CandidateCapability> ReadFile()
        {
            if (!Next())
            {
                throw Refused("the file is empty", 0);
            }

            ExpectObject("the file must hold an object");
            FileValues values = new();
            ReadFileProperties(ref values);
            if (Next())
            {
                throw Refused("the file holds tokens after the object", _lastOffset);
            }

            return CheckedFile(values);
        }

        // The properties of the file, one by one.
        private void ReadFileProperties(ref FileValues values)
        {
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndObject)
                {
                    return;
                }

                string property = PropertyName();
                long offset = _reader.TokenStartIndex;
                if (!Next())
                {
                    throw Refused("the file ends in the middle of a property", offset);
                }

                if (IsRepeat(property, values.HasContract, values.HasCapabilities))
                {
                    throw Refused("the property '" + property + "' is not unique", offset);
                }

                if (property == FileContractProperty)
                {
                    values.Contract = ReadText(FileContractProperty);
                    values.HasContract = true;
                }
                else if (property == FileCapabilitiesProperty)
                {
                    values.Capabilities = ReadCapabilities();
                    values.HasCapabilities = true;
                }
                else
                {
                    throw Refused(UnknownProperty(property), offset);
                }
            }

            throw Refused("the file ends in the middle of the file", _lastOffset);
        }

        // Tells whether a property of a file or of a row is there twice.
        private static bool IsRepeat(string property, bool firstThere, bool secondThere)
        {
            return (property == FileContractProperty && firstThere)
                || (property == FileCapabilitiesProperty && secondThere);
        }

        // The file after its properties: both properties are there, and the contract is the one
        // the reader takes.
        private readonly IReadOnlyDictionary<string, CandidateCapability> CheckedFile(FileValues values)
        {
            if (!values.HasContract)
            {
                throw Refused(FileContractProperty + " is required", 0);
            }

            if (!values.HasCapabilities || values.Capabilities is null)
            {
                throw Refused(FileCapabilitiesProperty + " is required", 0);
            }

            if (!string.Equals(values.Contract, Contract, StringComparison.Ordinal))
            {
                throw Refused(FileContractProperty + " must be " + Contract, 0);
            }

            return values.Capabilities;
        }

        // The capabilities of the file: the rows of each capability the reader knows.
        private Dictionary<string, CandidateCapability> ReadCapabilities()
        {
            ExpectObject("capabilities must be an object");
            Dictionary<string, CandidateCapability> capabilities = [with(StringComparer.Ordinal)];
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndObject)
                {
                    return capabilities;
                }

                string name = PropertyName();
                long offset = _reader.TokenStartIndex;
                if (!Candidates.Names.Contains(name))
                {
                    throw Refused(UnknownName(name, "capability"), offset);
                }

                if (!Next())
                {
                    throw Refused("the file ends in the middle of a capability", offset);
                }

                if (!capabilities.TryAdd(name, new CandidateCapability(name, ReadCapability(name))))
                {
                    throw Refused("the capability '" + name + "' is not unique", offset);
                }
            }

            throw Refused("the file ends in the middle of the capabilities", _lastOffset);
        }

        // One capability: the object whose rows property holds its rows.
        private IReadOnlyList<CandidateRow> ReadCapability(string capability)
        {
            ExpectObject("a capability must be an object");
            bool hasRows = false;
            IReadOnlyList<CandidateRow>? rows = null;
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndObject)
                {
                    break;
                }

                string property = PropertyName();
                long offset = _reader.TokenStartIndex;
                if (!Next())
                {
                    throw Refused("the file ends in the middle of a property", offset);
                }

                if (property == CapabilityRowsProperty)
                {
                    if (hasRows)
                    {
                        throw Refused("the property '" + CapabilityRowsProperty + "' is not unique", offset);
                    }

                    rows = ReadRows(capability);
                    hasRows = true;
                }
                else
                {
                    throw Refused(UnknownProperty(property), offset);
                }
            }

            if (!hasRows || rows is null)
            {
                throw Refused(CapabilityRowsProperty + " is required", _lastOffset);
            }

            return rows;
        }

        // The rows of one capability: a stable id, the builds the row holds for, and one payload,
        // a selector or a prefix, of the kind the reads of the layer take from the row.
        private IReadOnlyList<CandidateRow> ReadRows(string capability)
        {
            if (_reader.TokenType is not JsonTokenType.StartArray)
            {
                throw Refused(FileRowsProperty + " must be an array", _reader.TokenStartIndex);
            }

            List<CandidateRow> rows = [];
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndArray)
                {
                    return rows;
                }

                rows.Add(ReadRow(capability, rows));
            }

            throw Refused("the file ends in the middle of the rows", _lastOffset);
        }

        // One row of a capability: its properties, then its check.
        private CandidateRow ReadRow(string capability, IReadOnlyList<CandidateRow> rows)
        {
            if (_reader.TokenType is not JsonTokenType.StartObject)
            {
                throw Refused("a row must be an object", _reader.TokenStartIndex);
            }

            RowValues values = new();
            ReadRowProperties(ref values);
            return CheckedRow(capability, rows, values);
        }

        // The properties of a row, one by one.
        private void ReadRowProperties(ref RowValues values)
        {
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndObject)
                {
                    return;
                }

                string property = PropertyName();
                long offset = _reader.TokenStartIndex;
                if (!Next())
                {
                    throw Refused("the file ends in the middle of a row", offset);
                }

                if (IsRepeat(property, values))
                {
                    throw Refused("the property '" + property + "' is not unique", offset);
                }

                if (property == RowIdProperty)
                {
                    values.Id = ReadText(RowIdProperty);
                    values.HasId = true;
                }
                else if (property == RowBuildsProperty)
                {
                    values.Builds = ReadBuilds();
                    values.HasBuilds = true;
                }
                else if (property == RowSelectorProperty)
                {
                    values.Selector = ReadBoundedText(RowSelectorProperty, MaxSelectorLength);
                    values.HasSelector = true;
                }
                else if (property == RowPrefixProperty)
                {
                    values.Prefix = ReadBoundedText(RowPrefixProperty, MaxPrefixLength);
                    values.HasPrefix = true;
                }
                else
                {
                    throw Refused(UnknownProperty(property), offset);
                }
            }

            throw Refused("the file ends in the middle of a row", _lastOffset);
        }

        // Tells whether a property of a row is there twice.
        private static bool IsRepeat(string property, RowValues values)
        {
            return (property == RowIdProperty && values.HasId)
                || (property == RowBuildsProperty && values.HasBuilds)
                || (property == RowSelectorProperty && values.HasSelector)
                || (property == RowPrefixProperty && values.HasPrefix);
        }

        // A row after its properties: its id is of the shape the ids take, it carries one
        // payload of the kind its capability id is read by, and its id is the only one of its
        // kind in the capability.
        private readonly CandidateRow CheckedRow(string capability, IReadOnlyList<CandidateRow> rows, RowValues values)
        {
            if (!values.HasId || values.Id is null)
            {
                throw Refused(RowIdProperty + " is required", _lastOffset);
            }

            if (!IsId(values.Id))
            {
                throw Refused(IdRule, _lastOffset);
            }

            if (values.HasSelector == values.HasPrefix)
            {
                throw Refused("a row takes a " + RowSelectorProperty + " or a " + RowPrefixProperty, _lastOffset);
            }

            if (Candidates.RowMismatch(
                    capability,
                    values.Id,
                    values.HasPrefix,
                    values.HasPrefix ? values.Prefix! : values.Selector!) is { } mismatch)
            {
                throw Refused(mismatch, _lastOffset);
            }

            if (rows.Any(row => string.Equals(row.Id, values.Id, StringComparison.Ordinal)))
            {
                throw Refused("the " + RowIdProperty + " of a row is not unique", _lastOffset);
            }

            return new CandidateRow(values.Id, values.Builds, IsPrefix: values.HasPrefix, Value: values.HasPrefix ? values.Prefix! : values.Selector!);
        }

        // The builds a row holds for: texts that are matched as prefixes of the build string,
        // one at least.
        private List<string> ReadBuilds()
        {
            if (_reader.TokenType is not JsonTokenType.StartArray)
            {
                throw Refused(RowBuildsProperty + " must be an array", _reader.TokenStartIndex);
            }

            List<string> builds = [];
            while (Next())
            {
                if (_reader.TokenType is JsonTokenType.EndArray)
                {
                    if (builds.Count is 0)
                    {
                        throw Refused("builds must hold at least one prefix", _lastOffset);
                    }

                    return builds;
                }

                builds.Add(ReadBuild());
            }

            throw Refused("the file ends in the middle of the builds", _lastOffset);
        }

        // One build prefix of a row.
        private readonly string ReadBuild()
        {
            if (_reader.TokenType is not JsonTokenType.String)
            {
                throw Refused("a build prefix must be a text", _reader.TokenStartIndex);
            }

            string prefix = _reader.GetString() ?? string.Empty;
            if (prefix.Length is 0 or > MaxPrefixLength || !IsPrintable(prefix))
            {
                throw Refused(BuildRule, _reader.TokenStartIndex);
            }

            return prefix;
        }

        // The next token of the file: false when the file ends. A file that is not JSON at all
        // refuses at the place of the last token that was read.
        private bool Next()
        {
            try
            {
                if (!_reader.Read())
                {
                    return false;
                }
            }
            catch (JsonException)
            {
                throw Refused("the file is not valid JSON", _lastOffset);
            }

            _lastOffset = _reader.TokenStartIndex;
            return true;
        }

        // The name of the property the reader stands on.
        private readonly string PropertyName()
        {
            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                throw Refused("the file holds a token that is not a property", _reader.TokenStartIndex);
            }

            return _reader.GetString() ?? string.Empty;
        }

        // The value the reader stands on, when it is an object.
        private readonly void ExpectObject(string reason)
        {
            if (_reader.TokenType is JsonTokenType.StartObject)
            {
                return;
            }

            throw Refused(reason, _reader.TokenStartIndex);
        }

        // The value of a property, when it is a text; null when the value is null, which means
        // the same as leaving the property out.
        private readonly string? ReadText(string property)
        {
            if (_reader.TokenType is JsonTokenType.Null)
            {
                return null;
            }

            if (_reader.TokenType is not JsonTokenType.String)
            {
                throw Refused(property + " must be a text", _reader.TokenStartIndex);
            }

            return _reader.GetString();
        }

        // The value of a property, when it is a text of printable ASCII within a length. A
        // payload key that is there with a null value is a malformed row, not an absent one:
        // the refusal is on the line of the null.
        private readonly string ReadBoundedText(string property, int max)
        {
            string text = ReadText(property) ?? throw Refused(property + " must be a text", _lastOffset);

            if (text.Length is 0 || text.Length > max)
            {
                throw Refused(TextRule(property, max), _lastOffset);
            }

            if (!IsPrintable(text))
            {
                throw Refused(TextRule(property, max), _lastOffset);
            }

            return text;
        }

        // Tells whether a text is of printable ASCII: no control character and no character
        // beyond the ASCII, so a value of the file reaches a script of the layer as it is written.
        private static bool IsPrintable(string text) =>
            text.All(character => character is >= ' ' and <= '~');

        // Tells whether a text may be the id of a row.
        private static bool IsId(string text) =>
            (text.Length is not 0 and <= MaxIdLength) && text.All(character => IsIdCharacter(character));

        // One character of the id of a row: a letter of the lower case, a digit or a dash.
        private static bool IsIdCharacter(char character) =>
            char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-';

        // The line of an unknown property or capability: the name only when it is a plain name,
        // so that no control character of the file reaches the console.
        private static string UnknownProperty(string property) => UnknownName(property, "property");

        private static string UnknownName(string name, string kind) =>
            SiteName.IsPlain(name) ? "unknown " + kind + " '" + name + "'" : "unknown " + kind;

        // The refusal of the file at a place: the name of the file, the reason and the line.
        private readonly CandidatesException Refused(string reason, long offset) =>
            new(string.Create(CultureInfo.InvariantCulture, $"{_fileName}: {reason} (line {LineOf(offset)})"));

        // The line of the file where the place is.
        private readonly int LineOf(long offset)
        {
            int line = 1;
            int limit = (int)Math.Min(Math.Max(offset, 0), _bytes.Length);
            for (int index = 0; index < limit; index++)
            {
                if (_bytes[index] == (byte)'\n')
                {
                    line++;
                }
            }

            return line;
        }
    }

    // The names of the properties of a file, of a capability and of a row; the facade of the
    // config of the table writes a candidates file with them, in this order.
    internal const string FileContractProperty = "contract";
    internal const string FileCapabilitiesProperty = "capabilities";
    internal const string CapabilityRowsProperty = "rows";
    private const string FileRowsProperty = CapabilityRowsProperty;
    internal const string RowIdProperty = "id";
    internal const string RowBuildsProperty = "builds";
    internal const string RowSelectorProperty = "selector";
    internal const string RowPrefixProperty = "prefix";

    // The rules of a value, as the refusals name them.
    private static string IdRule =>
        string.Create(CultureInfo.InvariantCulture, $"id must be 1-{MaxIdLength} characters of a-z, 0-9 and -");

    private static string BuildRule =>
        string.Create(CultureInfo.InvariantCulture, $"a build prefix must be 1-{MaxPrefixLength} printable ASCII characters");

    private static string TextRule(string property, int max) =>
        string.Create(CultureInfo.InvariantCulture, $"{property} must be 1-{max} printable ASCII characters");

    // The values of the properties of a file, before they are checked.
    private struct FileValues
    {
        internal string? Contract;
        internal bool HasContract;
        internal Dictionary<string, CandidateCapability>? Capabilities;
        internal bool HasCapabilities;
    }

    // The values of the properties of a row, before they are checked.
    private struct RowValues
    {
        internal string? Id;
        internal bool HasId;
        internal List<string>? Builds;
        internal bool HasBuilds;
        internal string? Selector;
        internal bool HasSelector;
        internal string? Prefix;
        internal bool HasPrefix;
    }
}
