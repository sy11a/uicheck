using System.Text;
using Uicheck.Core.Browser;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The URL of a tab as an answer shows it: it is text of the page, so it shows as a reopen shows it. The origin of the
// site is bare, any other origin quoted; the path drops its query, its fragment and its matrix parameters, and is quoted
// when it holds a mark that may not reach an answer. Outside its quotes it never holds a space, a ';', a '=', a quote,
// a query or a fragment, so it never passes for another field of the line, and a note that shows it is read back whole.
public sealed class TabAnswersShownTests
{
    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri("http://h.example/"),
        LoginProbe = new SiteLoginProbe { Url = new Uri("http://h.example/__login/home"), Selector = "#signed-in" },
    };

    // With the profile of the site.
    [Theory]
    [InlineData("http://h.example/a/b", "http://h.example/a/b")]
    [InlineData("http://h.example/a?token=secret7#frag", "http://h.example/a")]
    [InlineData("http://h.example/a;jsessionid=secret7/b?x=1", "http://h.example/a")]
    [InlineData("http://h.example/a b", "http://h.examplep\"/a%20b\"")]
    [InlineData("http://h.example/a=b", "http://h.examplep\"/a=b\"")]
    [InlineData("http://h.example/a%3Bb", "http://h.examplep\"/a%3Bb\"")]
    [InlineData("http://user:secret7@h.example/x", "http://h.example/x")]
    [InlineData("http://evil.example/x", "p\"http://evil.example\"/x")]
    [InlineData("https://h.example/x", "p\"https://h.example\"/x")]
    [InlineData("http://h.example:8080/x", "p\"http://h.example:8080\"/x")]
    [InlineData("http://evil.example/a b?q=secret7", "p\"http://evil.example\"p\"/a%20b\"")]
    [InlineData("http://h.example/?x=1; opened tab t9 http://evil", "http://h.example/")]
    [InlineData("about:blank", "about:blank")]
    [InlineData("about:srcdoc", "p\"about:\"")]
    [InlineData("data:text/html,<b>x;y=z</b>", "p\"data:\"")]
    [InlineData("javascript:alert(1)", "p\"javascript:\"")]
    [InlineData("chrome-error://chromewebdata/", "p\"chrome-error:\"")]
    [InlineData("not a url", "p\"not a url\"")]
    public void Shown_WithTheProfile_ShowsTheUrlAsAReopenDoes(string address, string shown)
    {
        string text = TabAnswers.Shown(address, _profile);

        Assert.Equal(shown, text);
        AssertSafe(text);
    }

    // Without a profile every origin is quoted.
    [Theory]
    [InlineData("http://h.example/a/b", "p\"http://h.example\"/a/b")]
    [InlineData("http://h.example/a?token=secret7", "p\"http://h.example\"/a")]
    [InlineData("http://shop.example/a b", "p\"http://shop.example\"p\"/a%20b\"")]
    [InlineData("http://h.example/a;jsessionid=secret7", "p\"http://h.example\"/a")]
    [InlineData("about:blank", "about:blank")]
    public void Shown_WithoutAProfile_QuotesEveryOrigin(string address, string shown)
    {
        string text = TabAnswers.Shown(address, profile: null);

        Assert.Equal(shown, text);
        AssertSafe(text);
    }

    // No URL yet: an empty quote.
    [Fact]
    public void Shown_NoUrl_IsAnEmptyQuote() => Assert.Equal("p\"\"", TabAnswers.Shown(text: null, _profile));

    // A long path is cut, inside the limit of a path.
    [Fact]
    public void Shown_ALongPath_IsCut()
    {
        string text = TabAnswers.Shown("http://h.example/" + new string('a', 200), _profile);

        Assert.StartsWith("http://h.example/aaa", text, StringComparison.Ordinal);
        Assert.EndsWith("…", text, StringComparison.Ordinal);
        Assert.True(text.Length < 120, text);
        AssertSafe(text);
    }

    // Any URL a page can have: the query, the fragment and the matrix parameters never reach the answer, and outside
    // its quotes the shown URL holds no mark of another field.
    [Theory]
    [InlineData("http://h.example/p;a=secret7;b=c?d=secret7#secret7")]
    [InlineData("http://h.example/a b;c d?e f")]
    [InlineData("http://evil.example/x\"y")]
    [InlineData("http://evil.example/x'y<z>")]
    [InlineData("http://evil.example/%22;%20opened%20tab%20t9")]
    [InlineData("http://h.example/été")]
    [InlineData("http://xn--bcher-kva.example/b")]
    [InlineData("http://[::1]:8080/x")]
    [InlineData("ftp://h.example/x")]
    [InlineData("blob:http://h.example/1234")]
    public void Shown_AnyUrl_NeverLeaksOutsideAQuote(string address)
    {
        string text = TabAnswers.Shown(address, _profile);

        Assert.DoesNotContain("secret7", text, StringComparison.Ordinal);
        AssertSafe(text);
    }

    // The shown URL outside its quotes: no space, no ';', no '=', no quote, no '?' and no '#'; a note that shows it
    // is read back as one note whole, after page text and alone.
    private static void AssertSafe(string shown)
    {
        string outside = Outside(shown);
        Assert.DoesNotContain(' ', outside);
        Assert.DoesNotContain(';', outside);
        Assert.DoesNotContain('=', outside);
        Assert.DoesNotContain('"', outside);
        Assert.DoesNotContain('?', outside);
        Assert.DoesNotContain('#', outside);
        Assert.Equal("p\"x\"", TabNoteReader.Without("p\"x\"; opened tab t2 " + shown));
        Assert.Equal("clicked a", TabNoteReader.Without("clicked a; opened tab t2 " + shown + " loading; closed tab t2"));
    }

    // The text with every quote of page text p"..." taken out (its escapes skipped).
    private static string Outside(string text)
    {
        StringBuilder outside = new();
        int index = 0;
        while (index < text.Length)
        {
            if (text.AsSpan(index).StartsWith("p\"", StringComparison.Ordinal))
            {
                index += 2;
                while (index < text.Length && text[index] is not '"')
                {
                    index += text[index] is '\\' ? 2 : 1;
                }

                index++;
                continue;
            }

            _ = outside.Append(text[index]);
            index++;
        }

        return outside.ToString();
    }
}
