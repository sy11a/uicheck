using Xunit;

namespace Uicheck.Browser.Tests;

// The candidates of a layer are the layer instance's own: its constructor takes the environment of its process, and
// the site it starts with names the overlay file read under it. The tests here give their layers environments of the
// labs alone, so no file of the user is read; they still run one at a time, each writing and removing the file of the
// overlay of its site around its reads.
[CollectionDefinition(nameof(CandidatesAlone), DisableParallelization = true)]
public sealed class CandidatesAlone;
