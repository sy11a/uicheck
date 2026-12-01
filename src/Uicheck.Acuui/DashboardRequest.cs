namespace Uicheck.Acuui;

/// <summary>
/// One pair of the request log of a dashboard.
/// </summary>
/// <param name="Method">The method of the requests.</param>
/// <param name="Path">The path of the requests, without a query.</param>
/// <param name="Count">How many of them the page made.</param>
internal sealed record DashboardRequest(string Method, string Path, int Count);
