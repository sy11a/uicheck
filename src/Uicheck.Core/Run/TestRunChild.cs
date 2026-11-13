namespace Uicheck.Core.Run;

/// <summary>
/// The root process of one run of the test runner, as the run lock names it: its process id
/// and its start, so that a process that later gets the same id is never taken for it.
/// </summary>
/// <param name="ProcessId">The id of the process.</param>
/// <param name="Start">
/// The start of the process in digits, as the runner reads it: the start time of
/// <c>/proc/&lt;pid&gt;/stat</c> on Linux, the ticks of its start time in UTC elsewhere.
/// </param>
public sealed record TestRunChild(int ProcessId, string Start);
