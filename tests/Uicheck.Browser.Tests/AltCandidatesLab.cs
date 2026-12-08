namespace Uicheck.Browser.Tests;

// A second candidates lab in the same test process: its site is another profile, "alt", so the layer of its host reads
// the overlay of its site out of alt.candidates.json and never out of the file of the lab beside it — also when the
// two labs share one config directory, as two sites of one user do.
public sealed class AltCandidatesLab : CandidatesLab
{
    protected override string SiteName => "alt";
}
