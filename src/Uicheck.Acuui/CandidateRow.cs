namespace Uicheck.Acuui;

/// <summary>
/// One row of a candidates table: a product marker of one concern, either a CSS selector the
/// scripts of the layer query, or a literal prefix the scripts and the selectors of the layer
/// compose. A row carries <c>builds</c> when it holds for particular builds only: one of its
/// entries must be a prefix of the build string the layer read from the page, else the row is
/// skipped for that read.
/// </summary>
/// <param name="Id">The stable name of the concern the row holds.</param>
/// <param name="Builds">The prefixes of the builds the row holds for; null when it holds for every build.</param>
/// <param name="IsPrefix">True when the value is a literal prefix; false when it is a CSS selector.</param>
/// <param name="Value">The selector or the prefix, as the file carries it.</param>
internal sealed record CandidateRow(string Id, IReadOnlyList<string>? Builds, bool IsPrefix, string Value)
{
    // Tells whether the row holds for a build: builds absent, or the build carries one of the
    // entries as its prefix.
    public bool Covers(string? build)
    {
        if (Builds is null)
        {
            return true;
        }

        return build is not null && Builds.Any(entry => build.StartsWith(entry, StringComparison.Ordinal));
    }
}
