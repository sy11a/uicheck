using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests;

// The grammar of the key of press, checked before the browser sees it: Playwright key names and chords of modifiers
// joined by '+', each modifier once and only before the key, names case-sensitive, one printable ASCII character as a
// key. Anything else is refused with one line, bad key: "<key>", exit 2, the key escaped and cut so it never breaks
// the line of the answer.
public sealed class PressKeyTests
{
    // The keys the command must take: Esc, Enter, Tab, edit and grid keys, the save chords, a shifted filter key.
    [Theory]
    [InlineData("Escape")]
    [InlineData("Enter")]
    [InlineData("Tab")]
    [InlineData("F2")]
    [InlineData("F5")]
    [InlineData("ArrowDown")]
    [InlineData("Insert")]
    [InlineData("Delete")]
    [InlineData("Control+s")]
    [InlineData("Control+Shift+s")]
    [InlineData("Control+Insert")]
    [InlineData("Shift+F")]
    public void IsValid_TheKeysThePressCommandMustTake_AreValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // More names of the US keyboard of Playwright, and chords of every modifier.
    [Theory]
    [InlineData("Backspace")]
    [InlineData("Space")]
    [InlineData("Home")]
    [InlineData("End")]
    [InlineData("PageUp")]
    [InlineData("PageDown")]
    [InlineData("ArrowLeft")]
    [InlineData("ArrowUp")]
    [InlineData("ArrowRight")]
    [InlineData("F1")]
    [InlineData("F12")]
    [InlineData("KeyA")]
    [InlineData("KeyZ")]
    [InlineData("Digit0")]
    [InlineData("Digit9")]
    [InlineData("Numpad0")]
    [InlineData("NumpadEnter")]
    [InlineData("Alt+F4")]
    [InlineData("Meta+KeyA")]
    [InlineData("ControlOrMeta+c")]
    [InlineData("Control+Delete")]
    [InlineData("Shift+Tab")]
    [InlineData("Control+Shift+Insert")]
    public void IsValid_OtherNamesAndChords_AreValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // Each modifier once in one chord, in any order: the chord with all five holds.
    [Theory]
    [InlineData("Alt+Control+ControlOrMeta+Meta+Shift+s")]
    [InlineData("Shift+Meta+ControlOrMeta+Control+Alt+Enter")]
    public void IsValid_EveryModifierOnce_IsValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // A modifier alone is a key too.
    [Theory]
    [InlineData("Shift")]
    [InlineData("Control")]
    [InlineData("Alt")]
    [InlineData("Meta")]
    [InlineData("ControlOrMeta")]
    [InlineData("Control+Shift")]
    public void IsValid_AModifierAsTheKey_IsValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // A '+' that starts a token is the character itself: Control++ is Control and '+', and '+' alone is a key.
    [Theory]
    [InlineData("Control++")]
    [InlineData("+")]
    [InlineData("Shift+Control++")]
    public void IsValid_ThePlusCharacterAsTheKey_IsValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // One printable ASCII character other than the space, the quote and the backslash is a key, either case.
    [Theory]
    [InlineData("s")]
    [InlineData("S")]
    [InlineData("F")]
    [InlineData("1")]
    [InlineData("!")]
    [InlineData("~")]
    [InlineData("/")]
    [InlineData("'")]
    [InlineData(";")]
    [InlineData("Control+/")]
    public void IsValid_OnePrintableCharacter_IsValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // The quote and the backslash as bare characters are refused: an accepted key is shown as it is in the answer, and
    // neither may reach the line there. The named keys Quote and Backslash press them.
    [Theory]
    [InlineData("\"")]
    [InlineData("\\")]
    [InlineData("Control+\"")]
    [InlineData("Shift+\\")]
    public void IsValid_TheBareQuoteOrBackslash_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    [Theory]
    [InlineData("Quote")]
    [InlineData("Backslash")]
    [InlineData("Shift+Quote")]
    [InlineData("Control+Backslash")]
    public void IsValid_TheNamedKeysQuoteAndBackslash_AreValid(string key) => Assert.True(PressKey.IsValid(key), key);

    // A key holds a modifier when a token is a modifier or a modifier key of one side, alone or in a chord.
    [Theory]
    [InlineData("Control+s")]
    [InlineData("Control+Shift+s")]
    [InlineData("Shift+F")]
    [InlineData("Alt+ArrowDown")]
    [InlineData("Meta+KeyA")]
    [InlineData("ControlOrMeta+c")]
    [InlineData("Control++")]
    [InlineData("Shift")]
    [InlineData("Control")]
    [InlineData("Alt")]
    [InlineData("Meta")]
    [InlineData("ControlOrMeta")]
    [InlineData("ShiftLeft")]
    [InlineData("ShiftRight")]
    [InlineData("ControlLeft")]
    [InlineData("ControlRight")]
    [InlineData("AltLeft")]
    [InlineData("AltRight")]
    [InlineData("MetaLeft")]
    [InlineData("MetaRight")]
    [InlineData("Shift+ControlLeft")]
    public void HoldsModifier_AModifierToken_IsTrue(string key) => Assert.True(PressKey.HoldsModifier(key), key);

    // A plain key holds none: named keys, characters, the '+' character, and names that only look like modifiers.
    [Theory]
    [InlineData("Escape")]
    [InlineData("Enter")]
    [InlineData("Tab")]
    [InlineData("F2")]
    [InlineData("ArrowDown")]
    [InlineData("Insert")]
    [InlineData("s")]
    [InlineData("S")]
    [InlineData("+")]
    [InlineData("KeyA")]
    [InlineData("Digit1")]
    [InlineData("CapsLock")]
    [InlineData("shift")]
    [InlineData("control")]
    [InlineData("AltGraph")]
    public void HoldsModifier_APlainKey_IsFalse(string key) => Assert.False(PressKey.HoldsModifier(key), key);

    [Fact]
    public void HoldsModifier_NoKey_Throws() => Assert.Throws<ArgumentNullException>(() => PressKey.HoldsModifier(null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void IsValid_NoKey_IsRefused(string? key) => Assert.False(PressKey.IsValid(key));

    // An empty token: the chord ends in '+' with nothing after it, or a '+' follows a '+' that ended a token and more
    // comes after it.
    [Theory]
    [InlineData("Control+")]
    [InlineData("Control+Shift+")]
    [InlineData("Control++s")]
    [InlineData("+Control")]
    public void IsValid_AnEmptyOrMalformedToken_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    // Only modifiers come before the last token.
    [Theory]
    [InlineData("s+Control")]
    [InlineData("Escape+Enter")]
    [InlineData("a+b")]
    [InlineData("Control+Escape+s")]
    [InlineData("Control+F2+Shift")]
    public void IsValid_ANonModifierBeforeTheLastToken_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    // Each modifier at most once, the key included.
    [Theory]
    [InlineData("Control+Control+s")]
    [InlineData("Shift+Control+Shift+s")]
    [InlineData("Shift+Shift")]
    [InlineData("Alt+Control+Alt")]
    public void IsValid_ARepeatedModifier_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    // Names are case-sensitive, as Playwright reads them; abbreviations are no names.
    [Theory]
    [InlineData("escape")]
    [InlineData("ENTER")]
    [InlineData("tab")]
    [InlineData("f2")]
    [InlineData("arrowdown")]
    [InlineData("control+s")]
    [InlineData("CONTROL+s")]
    [InlineData("ctrl+s")]
    [InlineData("Ctrl+S")]
    [InlineData("Esc")]
    [InlineData("Del")]
    [InlineData("Control+shift+s")]
    [InlineData("keya")]
    public void IsValid_AWrongCaseOrAnAbbreviation_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    [Theory]
    [InlineData("é")]
    [InlineData("ß")]
    [InlineData("Ω")]
    [InlineData("Control+é")]
    [InlineData("Escape\u00a0")]
    [InlineData("\u2028")]
    [InlineData("\ud83d\ude00")]
    public void IsValid_NonAscii_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    [Theory]
    [InlineData(" ")]
    [InlineData("Escape ")]
    [InlineData(" Escape")]
    [InlineData("Control+ s")]
    [InlineData("Control +s")]
    [InlineData("Page Down")]
    public void IsValid_ASpace_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    [Theory]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\u0000")]
    [InlineData("\u001b")]
    [InlineData("\u007f")]
    [InlineData("Control+\t")]
    [InlineData("Escape\n")]
    public void IsValid_AControlCharacter_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    // The media, the volume and the AltGraph keys are left out of the grammar.
    [Theory]
    [InlineData("AudioVolumeUp")]
    [InlineData("AudioVolumeDown")]
    [InlineData("AudioVolumeMute")]
    [InlineData("MediaPlayPause")]
    [InlineData("MediaTrackNext")]
    [InlineData("MediaTrackPrevious")]
    [InlineData("MediaStop")]
    [InlineData("AltGraph")]
    [InlineData("Control+AltGraph")]
    public void IsValid_ALeftOutKey_IsRefused(string key) => Assert.False(PressKey.IsValid(key), key);

    // A key holds at most 64 characters; no name of the grammar is that long, so the limit bounds what is read.
    [Fact]
    public void IsValid_OverSixtyFourCharacters_IsRefused()
    {
        string key = "Control+" + new string('s', PressKey.MaxChars - "Control+".Length + 1);

        Assert.Equal(64, PressKey.MaxChars);
        Assert.Equal(65, key.Length);
        Assert.False(PressKey.IsValid(key));
    }

    // The longest chord of the grammar fits in the limit.
    [Fact]
    public void IsValid_TheLongestChord_FitsInTheLimit()
    {
        const string Key = "Alt+Control+ControlOrMeta+Meta+Shift+NumpadMultiply";

        Assert.True(Key.Length <= PressKey.MaxChars);
        Assert.True(PressKey.IsValid(Key));
    }

    [Theory]
    [InlineData("Escape")]
    [InlineData("Control+Shift+s")]
    [InlineData("Control++")]
    public void Refusal_AValidKey_IsNull(string key) => Assert.Null(PressKey.Refusal(key));

    // The refused key is quoted as the agent's own text: exit 2, one line.
    [Theory]
    [InlineData("ctrl+s", "bad key: \"ctrl+s\"")]
    [InlineData("escape", "bad key: \"escape\"")]
    [InlineData("AltGraph", "bad key: \"AltGraph\"")]
    [InlineData("", "bad key: \"\"")]
    [InlineData(null, "bad key: \"\"")]
    public void Refusal_ARefusedKey_IsBadKeyQuotedExitTwo(string? key, string expected)
    {
        Answer? refusal = PressKey.Refusal(key);

        Assert.NotNull(refusal);
        Assert.Equal(expected, refusal.Line);
        Assert.Equal(ExitCode.Usage, refusal.Code);
        Assert.Equal(2, (int)refusal.Code);
    }

    // A key with a quote, a line break, a separator of answers or a forged page quote stays inside its one quote: the
    // quote and the controls are escaped, nothing else is added to the line.
    [Theory]
    [InlineData("a\"b", "bad key: \"a\\\"b\"")]
    [InlineData("Escape\nexit=0", "bad key: \"Escape\\nexit=0\"")]
    [InlineData("x\r\nstatus=200", "bad key: \"x\\r\\nstatus=200\"")]
    [InlineData("Enter; status=200", "bad key: \"Enter; status=200\"")]
    [InlineData("p\"Saved\"", "bad key: \"p\\\"Saved\\\"\"")]
    [InlineData("a\\b", "bad key: \"a\\\\b\"")]
    [InlineData("\u202eEnter", "bad key: \"\\u202eEnter\"")]
    public void Refusal_AHostileKey_CannotBreakTheLine(string key, string expected)
    {
        Answer refusal = PressKey.Refusal(key)!;

        Assert.Equal(expected, refusal.Line);
        Assert.DoesNotContain('\n', refusal.Line);
        Assert.DoesNotContain('\r', refusal.Line);
        Assert.False(refusal.Line.Contains(" p\"", StringComparison.Ordinal), refusal.Line);
    }

    // The refused key is cut at 40 characters with the count of the rest: a long key never makes a long answer.
    [Theory]
    [InlineData(41, "…(+1)")]
    [InlineData(65, "…(+25)")]
    [InlineData(10_000, "…(+9960)")]
    public void Refusal_ALongKey_IsCutWithTheCountOfTheRest(int length, string tail)
    {
        string key = new('x', length);

        Answer refusal = PressKey.Refusal(key)!;

        Assert.Equal("bad key: \"" + new string('x', 40) + tail + "\"", refusal.Line);
        Assert.True(refusal.Line.Length <= 64, refusal.Line);
    }

    // The cut counts the escapes: 39 characters and a quote is 41 characters escaped, so the escape is dropped whole.
    [Fact]
    public void Refusal_AnEscapeAtTheCut_IsDroppedWhole()
    {
        string key = new string('x', 39) + "\"";

        Assert.Equal("bad key: \"" + new string('x', 39) + "…(+2)\"", PressKey.Refusal(key)!.Line);
    }
}
