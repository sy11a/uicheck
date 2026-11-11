namespace Uicheck.Core.Host;

/// <summary>
/// The end of a host: its exit code and the line it says on the way out.
/// </summary>
/// <param name="Code">The exit code of the host.</param>
/// <param name="Message">The line the host says, or an empty string.</param>
public sealed record HostOutcome(int Code, string Message);
