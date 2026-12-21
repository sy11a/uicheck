using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The set command: it writes the value of an element of the page.
/// </summary>
public sealed class SetCommand : ElementCommand
{
    // The number of characters the value of the answer holds.
    private const int MaxValue = 80;

    // The most arguments of the set: the address and the value. The maximum of the command and
    // the lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 2;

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
    protected override int MaxArguments => MaxArgumentCount;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        args.Length > MaxArgumentCount ? TooMany() : null;

    /// <inheritdoc/>
    protected override bool ReadsTab => false;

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

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await WriteAsync(address, args, session.Context.Options.SiteLayer, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Writes the value into the element of a resolved address and says what was written: the
    /// work of the set command, in a session or on the page of a parked test. A target that is
    /// there but disabled or read-only answers <c>disabled: addr</c> or <c>read-only: addr</c>;
    /// so does one whose control wrapper the layer knows to be disabled or read-only, and a
    /// dropdown of the layer that does not hold the value refuses it before the write.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="args">The arguments of the command: the address, then the value.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the set.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> WriteAsync(
        Address address,
        IReadOnlyList<string> args,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(args);
        string value = args[1];

        // A target that is there but takes no input answers so at once: the driver would wait
        // for it to become enabled or editable until its timeout.
        if (await ElementState.RefusalAsync(address, writes: true, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (layer is { } site)
        {
            // The wrapper of a control of the layer may hold the disabled state the element
            // itself does not show, and a dropdown of the layer refuses a value it does not
            // hold: both before the write, which would run or wait for nothing.
            if (await site.StateRefusalAsync(address, writes: true, cancellationToken).ConfigureAwait(false) is { } wrapped)
            {
                return wrapped;
            }

            if (await site.ValueRefusalAsync(address, value, cancellationToken).ConfigureAwait(false) is { } noOption)
            {
                return noOption;
            }
        }

        string tag = await PageCall
            .BoundAsync(
                address.Locator.EvaluateAsync<string>("element => element.tagName.toLowerCase()"),
                PageCall.Bound,
                cancellationToken)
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

        // The value of the agent is escaped and cut as page text is: the answer stays on one
        // line whatever the value holds.
        string line = "set " + address.Logical + "=" + PageText.QuoteOwn(value, MaxValue);
        return new Answer(line, ExitCode.Ok);
    }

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
