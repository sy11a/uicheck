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

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken)
    {
        string value = args[1];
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
