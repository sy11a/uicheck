namespace Uicheck.Core.Run;

/// <summary>
/// The results of one category of a run: one run of the test runner filtered to it.
/// </summary>
/// <param name="Category">The category; it passed <c>ParkName.IsCategory</c>.</param>
/// <param name="Results">The results of its test results file, in its order; empty when no test carries it.</param>
public sealed record RunCategory(string Category, IReadOnlyList<TrxResult> Results);
