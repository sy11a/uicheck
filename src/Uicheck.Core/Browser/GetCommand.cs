using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The get command: it reads the value of an element of the page (decision 0002 B6).
/// </summary>
public sealed class GetCommand : ElementCommand
{
    /// <summary>
    /// Starts the get command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public GetCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "get";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <summary>
    /// Runs the get command on a page without a session: a direct answer of the layer
    /// included (decision 0002 B11). The caller owes the probe of the login and the map of
    /// the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the address first.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage page,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        return await RunOnPageAsync(
            page,
            layer,
            "get",
            args,
            async address => await AnswerAsync(address).ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await AnswerAsync(address).ConfigureAwait(false);

    // The answer of the get: the value of the element, quoted as text of the page.
    private static async Task<Answer> AnswerAsync(Address address)
    {
        string value = await ReadAsync(address.Locator).ConfigureAwait(false);
        return new Answer(PageText.Quote(value), ExitCode.Ok);
    }

    // The value of an element: the inputs, the textareas and the selects give their
    // value, the checkboxes and the radios say whether they are checked, and the rest
    // gives the text it shows.
    private static async Task<string> ReadAsync(ILocator locator)
    {
        string tag = await TagAsync(locator).ConfigureAwait(false);
        if (tag is "input")
        {
            string? type = await locator.GetAttributeAsync("type").ConfigureAwait(false);
            if (IsCheck(type))
            {
                bool isChecked = await locator.IsCheckedAsync().ConfigureAwait(false);
                return isChecked ? "checked" : "unchecked";
            }

            return await locator.InputValueAsync().ConfigureAwait(false);
        }

        if (tag is "textarea" or "select")
        {
            return await locator.InputValueAsync().ConfigureAwait(false);
        }

        return await locator.InnerTextAsync().ConfigureAwait(false);
    }

    // The tag of an element: the page tells it, and the browser does not.
    private static async Task<string> TagAsync(ILocator locator)
    {
        string tag = await locator
            .EvaluateAsync<string>("element => element.tagName.toLowerCase()")
            .ConfigureAwait(false);
        return tag ?? string.Empty;
    }

    // Tells whether the type of an input is a checkbox or a radio.
    private static bool IsCheck(string? type)
    {
        return string.Equals(type, "checkbox", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "radio", StringComparison.OrdinalIgnoreCase);
    }
}
