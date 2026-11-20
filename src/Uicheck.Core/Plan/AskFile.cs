using System.Text.Json;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

// One ask file q-<n>.json, contract uicheck-ask/1 (execution contract, section 5.1): plan text and
// run facts, never page text. The reading is strict: a file over 4 KB, with an unknown or a
// duplicate key, a value of another type or shape, or another contract is bad, and lookups
// ignore it.
internal sealed record AskFile
{
    // The states of an ask.
    internal const string Open = "open";
    internal const string Accepted = "accepted";
    internal const string Declined = "declined";

    // The most bytes of an ask file.
    internal const int MaxBytes = 4 * 1024;

    // The most characters of a text of an ask file.
    private const int MaxTextChars = PlanContract.MaxFieldChars;

    // The keys an ask file may hold.
    private static readonly string[] _keys =
    [
        "contract", "id", "state", "plan", "planSha256", "run", "step", "cmd", "addr", "screen", "briefKey",
        "why", "created", "answer", "answered",
    ];

    // The texts every ask file holds, none empty, in the order Parse takes them.
    private static readonly string[] _required = ["plan", "planSha256", "run", "step", "cmd", "addr", "why", "created"];

    // The options of the reading: no comments, no trailing commas, a flat file.
    private static readonly JsonDocumentOptions _options = new() { MaxDepth = 4 };

    internal int Number { get; init; }

    internal string State { get; init; } = Open;

    internal string Plan { get; init; } = string.Empty;

    internal string PlanSha256 { get; init; } = string.Empty;

    internal string Run { get; init; } = string.Empty;

    internal string Step { get; init; } = string.Empty;

    internal string Command { get; init; } = string.Empty;

    internal string Addr { get; init; } = string.Empty;

    internal string Screen { get; init; } = string.Empty;

    internal string? BriefKey { get; init; }

    internal string Why { get; init; } = string.Empty;

    internal string Created { get; init; } = string.Empty;

    // The answered address of an accepted ask; null otherwise.
    internal string? Answer { get; init; }

    // When the ask was answered; null while it is open.
    internal string? Answered { get; init; }

    // A new open ask out of the facts of a step.
    internal static AskFile New(int number, AskRequest request, string created)
    {
        return new AskFile
        {
            Number = number,
            Plan = request.Plan,
            PlanSha256 = request.PlanSha256,
            Run = request.Run,
            Step = request.Step,
            Command = request.Command,
            Addr = request.Addr,
            Screen = request.Screen,
            BriefKey = request.BriefKey,
            Why = request.Why,
            Created = created,
        };
    }

    // Tells whether the ask has the key of the request: (briefKey or "", screen, cmd, addr).
    internal bool Matches(AskRequest request)
    {
        return string.Equals(BriefKey ?? string.Empty, request.BriefKey ?? string.Empty, StringComparison.Ordinal)
            && string.Equals(Screen, request.Screen, StringComparison.Ordinal)
            && string.Equals(Command, request.Command, StringComparison.Ordinal)
            && string.Equals(Addr, request.Addr, StringComparison.Ordinal);
    }

    // The ask file at the path, as the ask of its number; null when it is bad or missing (then
    // missing says so). A link is never followed: it is bad.
    internal static AskFile? Read(string path, int number, out bool missing)
    {
        missing = false;
        byte[]? bytes;
        try
        {
            if (ParkFile.IsLink(path))
            {
                return null;
            }

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = ReadCapped(stream, MaxBytes);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            missing = true;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return bytes is null ? null : FromBytes(bytes, number);
    }

    // The ask of the bytes of a file, as Read takes them; null when the reader would call the file
    // bad (over 4 KB included).
    internal static AskFile? FromBytes(byte[] bytes, int number)
    {
        if (bytes.Length > MaxBytes)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, _options);
            return Parse(document.RootElement, number);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Not JSON, or a string that is no valid UTF-16: a bad file.
            return null;
        }
    }

    // The bytes of a stream when they are at most the cap; null when there are more.
    internal static byte[]? ReadCapped(Stream stream, int max)
    {
        byte[] buffer = new byte[max + 1];
        int length = 0;
        int read;
        while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
        {
            length += read;
        }

        return length > max ? null : buffer[..length];
    }

    // The JSON of the ask.
    internal byte[] Bytes()
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            json.WriteString("contract", AskStore.ContractName);
            json.WriteString("id", AskStore.IdOf(Number));
            json.WriteString("state", State);
            json.WriteString("plan", Plan);
            json.WriteString("planSha256", PlanSha256);
            json.WriteString("run", Run);
            json.WriteString("step", Step);
            json.WriteString("cmd", Command);
            json.WriteString("addr", Addr);
            json.WriteString("screen", Screen);
            NullableString(json, "briefKey", BriefKey);
            json.WriteString("why", Why);
            json.WriteString("created", Created);
            if (State is not Open)
            {
                WriteAnswer(json);
            }

            json.WriteEndObject();
        }

        return memory.ToArray();
    }

    // The answer of an answered ask: {"addr": ...} when it was accepted, null when declined.
    private void WriteAnswer(Utf8JsonWriter json)
    {
        if (Answer is null)
        {
            json.WriteNull("answer");
        }
        else
        {
            json.WriteStartObject("answer");
            json.WriteString("addr", Answer);
            json.WriteEndObject();
        }

        json.WriteString("answered", Answered ?? string.Empty);
    }

    // A string, or null.
    private static void NullableString(Utf8JsonWriter json, string name, string? value)
    {
        if (value is null)
        {
            json.WriteNull(name);
        }
        else
        {
            json.WriteString(name, value);
        }
    }

    // The ask out of its JSON; null when anything of it is not as the contract writes it.
    private static AskFile? Parse(JsonElement root, int number)
    {
        if (root.ValueKind is not JsonValueKind.Object || !KeysAreKnown(root) || !IsHead(root, number, out string state))
        {
            return null;
        }

        string? screen = Text(root, "screen", allowEmpty: true);
        List<string>? texts = Required(root);
        if (screen is null || texts is null || !ReadBriefKey(root, out string? briefKey)
            || !ReadAnswer(root, state, out string? answer, out string? answered))
        {
            return null;
        }

        return new AskFile
        {
            Number = number,
            State = state,
            Plan = texts[0],
            PlanSha256 = texts[1],
            Run = texts[2],
            Step = texts[3],
            Command = texts[4],
            Addr = texts[5],
            Why = texts[6],
            Created = texts[7],
            Screen = screen,
            BriefKey = briefKey,
            Answer = answer,
            Answered = answered,
        };
    }

    // Tells whether the file is an ask of this contract, of its number, in a known state.
    private static bool IsHead(JsonElement root, int number, out string state)
    {
        state = Text(root, "state") ?? string.Empty;
        return string.Equals(Text(root, "contract"), AskStore.ContractName, StringComparison.Ordinal)
            && string.Equals(Text(root, "id"), AskStore.IdOf(number), StringComparison.Ordinal)
            && state is Open or Accepted or Declined;
    }

    // The texts every ask holds, in the order of _required; null when one is missing or bad.
    private static List<string>? Required(JsonElement root)
    {
        List<string> texts = [];
        foreach (string key in _required)
        {
            if (Text(root, key) is not { } text)
            {
                return null;
            }

            texts.Add(text);
        }

        return texts;
    }

    // Tells whether every key of the object is a key of the contract, each at most once.
    private static bool KeysAreKnown(JsonElement root)
    {
        HashSet<string> seen = [with(StringComparer.Ordinal)];
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (!_keys.Contains(property.Name, StringComparer.Ordinal) || !seen.Add(property.Name))
            {
                return false;
            }
        }

        return true;
    }

    // The brief key: null or a text; false when it is missing or of another type.
    private static bool ReadBriefKey(JsonElement root, out string? briefKey)
    {
        briefKey = null;
        if (!root.TryGetProperty("briefKey", out JsonElement value))
        {
            return false;
        }

        if (value.ValueKind is JsonValueKind.Null)
        {
            return true;
        }

        briefKey = Text(root, "briefKey");
        return briefKey is not null;
    }

    // The answer of the ask: none while it is open; an object with the one key addr when it was
    // accepted; null when it was declined. False when the shape does not fit the state.
    private static bool ReadAnswer(JsonElement root, string state, out string? answer, out string? answered)
    {
        answer = null;
        answered = null;
        bool hasAnswer = root.TryGetProperty("answer", out JsonElement value);
        if (state is Open)
        {
            return !hasAnswer && !root.TryGetProperty("answered", out _);
        }

        answered = Text(root, "answered");
        if (!hasAnswer || answered is null)
        {
            return false;
        }

        if (state is Declined)
        {
            return value.ValueKind is JsonValueKind.Null;
        }

        bool flat = value.ValueKind is JsonValueKind.Object && KeysAreKnown(value) && value.EnumerateObject().Count() is 1;
        answer = flat ? Text(value, "addr") : null;
        return answer is not null;
    }

    // A text of the object: null when it is missing, of another type, too long, empty (unless
    // allowed), or holds a control or format character.
    private static string? Text(JsonElement element, string key, bool allowEmpty = false)
    {
        if (!element.TryGetProperty(key, out JsonElement value) || value.ValueKind is not JsonValueKind.String)
        {
            return null;
        }

        string text = value.GetString()!;
        bool fits = (allowEmpty || text.Length > 0) && text.Length <= MaxTextChars && PlanJson.IsPlainText(text);
        return fits ? text : null;
    }
}
