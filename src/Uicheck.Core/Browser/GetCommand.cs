using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The get command: it reads the value of an element of the page.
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

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await AnswerAsync(address, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads the element of a resolved address: its value, quoted as text of the page. The
    /// work of the get command, in a session or on the page of a parked test.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the get.</returns>
    public static async Task<Answer> AnswerAsync(Address address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        string value = await ReadAsync(address.Locator, cancellationToken).ConfigureAwait(false);
        return new Answer(PageText.Quote(value), ExitCode.Ok);
    }

    // The value of an element: the inputs, the textareas and the selects give their
    // value, the checkboxes and the radios say whether they are checked, and the rest
    // gives the text it shows.
    private static async Task<string> ReadAsync(ILocator locator, CancellationToken cancellationToken)
    {
        string tag = await TagAsync(locator, cancellationToken).ConfigureAwait(false);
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
    private static async Task<string> TagAsync(ILocator locator, CancellationToken cancellationToken)
    {
        string tag = await PageCall
            .BoundAsync(
                locator.EvaluateAsync<string>("element => element.tagName.toLowerCase()"),
                PageCall.Bound,
                cancellationToken)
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
