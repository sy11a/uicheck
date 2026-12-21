using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The state of an element as the page holds it now, in fixed words: whether it is disabled
/// or read-only, visible or hidden, checked or unchecked, expanded or collapsed, and focused.
/// The get reads it on the <c>@state</c> suffix; the set and the act read it before they
/// work, so a target that is there but takes no input answers at once instead of waiting
/// for the timeout of the driver.
/// </summary>
internal static class ElementState
{
    /// <summary>
    /// The word of a disabled element: a native control that is disabled (on its own or by
    /// its fieldset), or an element whose nearest holder of <c>aria-disabled</c> (itself or
    /// an ancestor, the wrapper of a control) says true.
    /// </summary>
    internal const string Disabled = "disabled";

    /// <summary>
    /// The word of a read-only element: a text input or a textarea marked read-only, or a
    /// non-native element whose own <c>aria-readonly</c> says true (a grid cell, a widget
    /// with a role that supports it). The word is never taken from an ancestor.
    /// </summary>
    internal const string ReadOnly = "read-only";

    // The time a target that takes no input may take to take it: a page that enables a
    // control a moment after it shows it is not refused.
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(1500);

    // The pause between two reads of a target that takes no input yet.
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(100);

    // The read of the state, in one call of the page. The words come in a fixed order and
    // only the ones that apply: the page gives none of its own text. Visible is the rule of
    // the driver: a box that is not empty and a computed visibility that is not hidden.
    private const string Script =
        """
        element => {
          const words = [];
          const near = name => {
            const holder = element.closest('[' + name + ']');
            return holder !== null && holder.getAttribute(name) === 'true';
          };
          const tag = element.tagName.toLowerCase();
          const type = (element.getAttribute('type') || '').toLowerCase();
          const box = tag === 'input' && (type === 'checkbox' || type === 'radio');
          const write = (tag === 'input' && !box) || tag === 'textarea';
          if (element.matches(':disabled') || near('aria-disabled')) {
            words.push('disabled');
          }
          const readonlyRole = ['grid', 'gridcell', 'columnheader', 'rowheader', 'textbox']
            .includes(element.getAttribute('role'));
          if ((write && element.readOnly) || (!write && tag !== 'select' && readonlyRole && element.getAttribute('aria-readonly') === 'true')) {
            words.push('read-only');
          }
          const rect = element.getBoundingClientRect();
          const shown = rect.width > 0 && rect.height > 0 && getComputedStyle(element).visibility !== 'hidden';
          words.push(shown ? 'visible' : 'hidden');
          const checked = element.getAttribute('aria-checked');
          if (box) {
            words.push(element.indeterminate ? 'mixed' : element.checked ? 'checked' : 'unchecked');
          } else if (checked === 'true' || checked === 'false' || checked === 'mixed') {
            words.push(checked === 'true' ? 'checked' : checked === 'false' ? 'unchecked' : 'mixed');
          }
          const expanded = element.getAttribute('aria-expanded');
          if (expanded === 'true' || expanded === 'false') {
            words.push(expanded === 'true' ? 'expanded' : 'collapsed');
          }
          const root = element.getRootNode();
          if (root.activeElement === element) {
            words.push('focused');
          }
          return words;
        }
        """;

    /// <summary>
    /// Reads the state of the first element of a locator.
    /// </summary>
    /// <param name="locator">The locator of the element.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The words of the state, in their fixed order.</returns>
    internal static async Task<IReadOnlyList<string>> ReadAsync(ILocator locator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locator);
        string[]? words = await PageCall
            .BoundAsync(locator.EvaluateAsync<string[]>(Script), PageCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        return words ?? [];
    }

    /// <summary>
    /// The answer of a target that is there but takes no input: <c>disabled: addr</c>, and for
    /// a write <c>read-only: addr</c>. A target that takes no input is read again for a short
    /// time, so a control the page enables a moment later is not refused. Null when the target
    /// takes input: the work goes on and the driver waits for what is left (a target that is
    /// covered or still moving).
    /// </summary>
    /// <param name="address">The resolved address of the target.</param>
    /// <param name="writes">True for a write (the set): a read-only target is refused as well.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the refusal; null when the target takes input.</returns>
    internal static async Task<Answer?> RefusalAsync(Address address, bool writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            IReadOnlyList<string> words = await ReadAsync(address.Locator, cancellationToken).ConfigureAwait(false);
            string? refused = Refused(words, writes);
            if (refused is null)
            {
                return null;
            }

            if (TimeProvider.System.GetElapsedTime(start) >= _settle)
            {
                return new Answer(refused + ": " + address.Logical, ExitCode.CheckFalse);
            }

            await Task.Delay(_pause, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // The word a target is refused by: disabled first, then read-only for a write; null when
    // it takes input.
    private static string? Refused(IReadOnlyList<string> words, bool writes)
    {
        if (words.Contains(Disabled, StringComparer.Ordinal))
        {
            return Disabled;
        }

        return writes && words.Contains(ReadOnly, StringComparer.Ordinal) ? ReadOnly : null;
    }
}
