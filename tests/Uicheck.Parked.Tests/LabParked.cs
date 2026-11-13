using Uicheck.Testing;

namespace Uicheck.Parked.Tests;

// The parked test the tests drive: a ParkedTest whose protected helpers are open to the tests. Its
// name is the name of the type of a parked test: ASCII capital, letters and digits.
internal sealed class LabParked(string site) : ParkedTest
{
    protected override string Site => site;

    public async Task OpenStepAsync(params string[] args) => await OpenAsync(args);

    public async Task SetStepAsync(params string[] args) => await SetAsync(args);

    public async Task ActStepAsync(params string[] args) => await ActAsync(args);

    public async Task ExpectGetStepAsync(string expected, params string[] args) =>
        await ExpectGetAsync(expected, args);

    public async Task ExpectNetStepAsync(string glob, string? path, int count, params NetExpect[] expected) =>
        await ExpectNetAsync(glob, path, count, expected);

    public async Task MarkStepAsync() => await MarkAsync();

    public async Task ExpectFreshStepAsync() => await ExpectFreshAsync();

    public async Task ExpectTreeStepAsync(string address, string baseline, string sourceFile) =>
        await ExpectTreeAsync(address, baseline, sourceFile);

    public async Task ExpectShotStepAsync(string address, string baseline, string sourceFile) =>
        await ExpectShotAsync(address, baseline, sourceFile);
}
