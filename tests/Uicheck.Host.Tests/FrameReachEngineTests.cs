using System.Reflection;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Host.Tests;

// The engine of the check of a frame on its own: its script is made in the main world of an empty page with windows
// of the test in place of the window of the frame, of its top and of its parent, and its query is run on the document
// of the page. The verdict is yes only for a window nested in its top, on the origin of the top, with neither window in
// a fenced frame: a fenced frame (its own top and parent, no frame element, a fence) is never yes, nor is a fence that
// is no accessor of the browser (a name of the document in its place), nor a getter of it that throws. A seal word
// matches only on yes: mark marks the document, held matches a document that holds the mark and no other. The page is
// one of a browser of Playwright this class launches: it starts a browser, so it is large (R-025).
public sealed class FrameReachEngineTests(EngineBrowser browser) : IClassFixture<EngineBrowser>
{
    // Makes the windows of a case, the engine with them in place of self, top and parent, and counts what its query
    // matches for each word given, in order: a word "other:" and a word runs the query on a new empty document.
    private const string Harness = """
        ([script, name, words]) => {
          const origin = 'http://127.0.0.1:1';
          const fence = (w, value) => Object.defineProperty(w, 'fence', { get() { return value; }, configurable: true });
          let top = { origin };
          let self = { origin, frameElement: {} };
          fence(top, null);
          fence(self, null);
          let parent = top;
          switch (name) {
            case 'nested': break;
            case 'fenced': { const f = { origin, frameElement: null }; fence(f, {}); self = f; top = f; parent = f; break; }
            case 'self-fenced': fence(self, {}); break;
            case 'top-fenced': fence(top, {}); break;
            case 'fence-a-name': Object.defineProperty(self, 'fence', { value: document.createElement('p'), configurable: true }); break;
            case 'fence-throws': Object.defineProperty(self, 'fence', { get() { throw new Error('no fence'); }, configurable: true }); break;
            case 'own-top': top = self; parent = self; break;
            case 'own-parent': parent = self; break;
            case 'no-frame-element': self.frameElement = null; break;
            case 'opaque': self.origin = 'null'; top.origin = 'null'; break;
            case 'other-origin': self.origin = 'http://other.example'; break;
            default: throw new Error('no case ' + name);
          }
          const engine = new Function('self', 'top', 'parent', 'return (' + script + ');')(self, top, parent);
          const other = document.implementation.createHTMLDocument('');
          return words.map(word => word.startsWith('other:')
            ? engine.queryAll(other, word.slice(6)).length
            : engine.queryAll(document, word).length).join(' ');
        }
        """;

    // The script of the engine, as the tool registers it.
    private static string Script =>
        (string)typeof(FrameReach).GetField("Script", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    // The counts of the query of the engine for the words given, in the case given, in a new page.
    private async Task<string> CountsAsync(string name, params string[] words)
    {
        IPage page = await browser.NewPageAsync();
        try
        {
            string counts = await page.EvaluateAsync<string>(Harness, new object[] { Script, name, words });
            return counts;
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    // The verdict of each case: the counts of yes and of no.
    [Theory]
    [InlineData("nested", "1 0")]
    [InlineData("fenced", "0 1")]
    [InlineData("self-fenced", "0 1")]
    [InlineData("top-fenced", "0 1")]
    [InlineData("fence-a-name", "0 1")]
    [InlineData("fence-throws", "0 1")]
    [InlineData("own-top", "0 1")]
    [InlineData("own-parent", "0 1")]
    [InlineData("no-frame-element", "0 1")]
    [InlineData("opaque", "0 1")]
    [InlineData("other-origin", "0 1")]
    public async Task Engine_TheVerdictOfAWindow_IsYesOnlyForANestedWindowOfTheOriginOutsideAFenceAsync(string name, string counts)
    {
        string line = await CountsAsync(name, "yes", "no");

        Assert.Equal(counts, line);
    }

    // On yes: mark marks the document; held matches it with that mark only, and no other document; a document that holds
    // a mark still answers the plain words.
    [Fact]
    public async Task Engine_TheWordsOfASeal_OnYes_MarkAndFindTheDocumentAsync()
    {
        string line = await CountsAsync(
            "nested",
            "held-A",
            "mark-A",
            "held-A",
            "held-B",
            "other:held-A",
            "yes",
            "no");

        Assert.Equal("0 1 1 0 0 1 0", line);
    }

    // On no (a fenced frame): the words of a seal match nothing, and mark leaves no mark held would find.
    [Fact]
    public async Task Engine_TheWordsOfASeal_OnNo_MatchNothingAsync()
    {
        string line = await CountsAsync("fenced", "mark-A", "held-A", "no");

        Assert.Equal("0 0 1", line);
    }
}
