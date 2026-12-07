using System.Text.RegularExpressions;
using Uicheck.Core;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck dialog --help` through the entry point: the description of the command holds the forms and the
// answers of the dialogs, so the help must render them. The console and the environment are process-wide,
// so these tests run one at a time.
[Collection("console")]
public sealed partial class DialogHelpTests
{
    // The words and the quotes of the answers as the code writes them: the words of the command, the quote of a value of
    // the agent (the text of a prompt, no page-data marker) and the quote of a message of the page (with the marker).
    private static readonly string _ownText = PageText.QuoteOwn("<text>");

    // No production constant holds the answer line of an unarmed session (DialogCommand writes it as a literal).
    private const string NotArmed = "dialog not armed";

    private static readonly string _pageMessage = PageText.Quote("<message>");

    // The skill's pointer bullet delegates the forms and the answers of the dialogs to `dialog --help`,
    // so the help must hold them: one row per token, one token per rendered line. A token that holds a word
    // or a quote of the code is built from it, so a change of the code that the help does not follow fails here.
    public static TheoryData<string> Tokens()
    {
        return
        [
            $"`dialog {DialogWords.Accept} [<text>]` or `dialog {DialogWords.Dismiss}`; `dialog` alone tells the arm; "
                + $"`dialog disarm` takes it away (answers `{NotArmed}`).",
            $"`dialog armed {DialogWords.Accept}[ {_ownText}]`",
            $"`dialog armed {DialogWords.Dismiss}`",
            $"`{NotArmed}`",
            "` (replaced <old>)`",
            $"`; dialog <type> t<n> {_pageMessage} {DialogWords.Dismiss}ed`",
            $"`; dialog <type> t<n> {_pageMessage} {DialogWords.Accept}ed|{DialogWords.Dismiss}ed[ armed]`",
            "`; dialogs +<n> more`",
            "(`dialog`, check unverified)",
            "a restart disarms",
        ];
    }

    [Theory]
    [MemberData(nameof(Tokens))]
    public void DialogHelp_HoldsTheFormsAndAnswersOfTheDialogs(string token)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string _) = sandbox.Run("dialog", "--help");

        Assert.Equal(0, exitCode);
        Assert.Contains(Collapsed(token), Collapsed(output), StringComparison.Ordinal);
    }

    // The shapes the help states are the shapes of a real quote: the text of a prompt is quoted as the agent's own and
    // carries no marker of page data, and a message of the page carries it.
    [Fact]
    public void DialogHelp_TheQuotesItStates_AreTheQuotesTheCodeWrites()
    {
        Assert.Equal("\"<text>\"", _ownText);
        Assert.StartsWith("p\"", _pageMessage, StringComparison.Ordinal);
        Assert.EndsWith("\"", _pageMessage, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Whitespace { get; }

    // The text with its line ends made "\n" and every run of whitespace one space.
    private static string Collapsed(string text) =>
        Whitespace.Replace(text.Replace("\r\n", "\n", StringComparison.Ordinal), " ");
}
