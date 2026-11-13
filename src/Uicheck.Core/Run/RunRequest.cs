namespace Uicheck.Core.Run;

/// <summary>
/// One run of the parked tests of a site, as the command hands it over: every path whole and
/// already checked by its guard (the state directory by <c>StateDirectoryGuard</c>, the
/// directory of the park by <c>ParkDirGuard</c>), the categories checked by
/// <c>ParkName.IsCategory</c>.
/// </summary>
/// <param name="Site">The name of the site.</param>
/// <param name="ParkDir">The directory of the park.</param>
/// <param name="StateDirectory">The state directory of the site.</param>
/// <param name="ConfigDirectory">The config directory of the user.</param>
/// <param name="WorkingDirectory">The current directory of uicheck: no <c>dotnet</c> is taken from it.</param>
/// <param name="Categories">The categories of the run, in order.</param>
/// <param name="TimeoutSeconds">
/// The budget of the whole run, from <see cref="RunExecution.MinTimeoutSeconds"/> to
/// <see cref="RunExecution.MaxTimeoutSeconds"/>.
/// </param>
public sealed record RunRequest(
    string Site,
    string ParkDir,
    string StateDirectory,
    string ConfigDirectory,
    string WorkingDirectory,
    IReadOnlyList<string> Categories,
    int TimeoutSeconds);
