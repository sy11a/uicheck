using System.Globalization;

namespace Uicheck.Core.Browser;

/// <summary>
/// The bounds of the tables of a tab, and the words of an answer read from a table that lost
/// rows. A tab in the background may run for a long time without a mark: past its bound a table
/// lets its oldest rows go and counts them, so its memory stays bounded and no answer reads it as
/// whole.
/// </summary>
internal static class TabTables
{
    /// <summary>
    /// The most rows a net table keeps: past it the oldest row goes and is counted.
    /// </summary>
    internal const int MaxNetRows = 5000;

    /// <summary>
    /// The most errors a tab keeps: past it the oldest goes, its text is lost and its count is
    /// kept.
    /// </summary>
    internal const int MaxErrors = 1000;

    /// <summary>
    /// The words after the count of a net answer read from tables that lost rows: the count holds
    /// the rows kept only, so no expectation reads it as the count of every request.
    /// </summary>
    /// <param name="dropped">The rows the tables lost.</param>
    /// <returns>The words, for example <c>, 120 older rows dropped</c>.</returns>
    internal static string NetDropped(int dropped) =>
        string.Create(CultureInfo.InvariantCulture, $", {dropped} older {(dropped is 1 ? "row" : "rows")} dropped");

    /// <summary>
    /// The note of an errors answer whose tab lost the texts of errors (the oldest past the bound
    /// of a tab, the newest past the bound of a page held while the core made one): the counts
    /// still count them.
    /// </summary>
    /// <param name="dropped">The errors whose texts went.</param>
    /// <returns>The note, for example <c>; 120 error texts not kept</c>.</returns>
    internal static string ErrorsDropped(int dropped) =>
        string.Create(CultureInfo.InvariantCulture, $"; {dropped} error {(dropped is 1 ? "text" : "texts")} not kept");
}
