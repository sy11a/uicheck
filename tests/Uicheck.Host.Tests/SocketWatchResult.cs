namespace Uicheck.Host.Tests;

// What the watch of the socket file saw: the looks, the looks that missed the file, the events of the file (deleted,
// created, renamed) and the errors of the watch, which would mean lost events.
internal sealed record SocketWatchResult(int Probes, int Missing, string[] Events, int WatchErrors);
