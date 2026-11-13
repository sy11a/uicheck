using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The set command: it writes the value of an element of the page (decision 0002 B6).
/// </summary>
public sealed class SetCommand : ElementCommand
{
    // The number of characters the value of the answer holds.
    private const int MaxValue = 80;

    /// <summary>
    /// Starts the set command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public SetCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "set";

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length < 2)
        {
            return new Answer("set needs a value", ExitCode.Usage);
        }

        return await base.RunInPageAsync(session, args, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the set command on a page without a session (decision 0002 B11). The caller owes
    /// the probe of the login and the map of the exceptions that <see cref="BrowserCommand"/>
    /// gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the address, then the value.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage page,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count < 2)
        {
            return new Answer("set needs a value", ExitCode.Usage);
        }

        string value = args[1];
        return await RunOnPageAsync(
            page,
            layer,
            "set",
            args,
            async address => await WriteAsync(address, value).ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await WriteAsync(address, args[1]).ConfigureAwait(false);

    // Writes the value into the element and says what was written.
    private static async Task<Answer> WriteAsync(Address address, string value)
    {
        string tag = await address.Locator
            .EvaluateAsync<string>("element => element.tagName.toLowerCase()")
            .ConfigureAwait(false);
        if (tag is "select")
        {
            // The value of a select is the value of an option or the label of one.
            _ = await address.Locator.SelectOptionAsync(value).ConfigureAwait(false);
        }
        else if (tag is "input")
        {
            string? type = await address.Locator.GetAttributeAsync("type").ConfigureAwait(false);
            if (IsCheck(type))
            {
                await address.Locator.SetCheckedAsync(IsChecked(value)).ConfigureAwait(false);
            }
            else
            {
                await address.Locator.FillAsync(value).ConfigureAwait(false);
            }
        }
        else
        {
            await address.Locator.FillAsync(value).ConfigureAwait(false);
        }

        string line = "set " + address.Logical + "=\"" + Cut(value) + "\"";
        return new Answer(line, ExitCode.Ok);
    }

    // The value of the answer: it is cut, so that the answer stays on one line.
    private static string Cut(string value) =>
        value.Length <= MaxValue ? value : value[..MaxValue];

    // Tells whether the type of an input is a checkbox or a radio.
    private static bool IsCheck(string? type)
    {
        return string.Equals(type, "checkbox", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "radio", StringComparison.OrdinalIgnoreCase);
    }

    // Tells whether the value of the agent means that the box is checked.
    private static bool IsChecked(string value)
    {
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "checked", StringComparison.OrdinalIgnoreCase);
    }
}
