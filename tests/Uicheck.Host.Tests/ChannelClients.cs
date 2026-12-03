using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// The raw clients of a test, each one connected and then sending its command; they close together at the end of the
// test, and none of them runs longer than the limit.
internal sealed class ChannelClients : IAsyncDisposable
{
    private readonly List<ChannelClient> _clients = [];
    private readonly CancellationTokenSource _limit;

    public ChannelClients(TimeSpan limit)
    {
        _limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _limit.CancelAfter(limit);
    }

    public IReadOnlyList<ChannelClient> All => _clients;

    // Connects one client and sends the command on it; the client is connected when this returns.
    public async Task<ChannelClient> SendAsync(HostPaths paths, string command)
    {
        ChannelClient client = new(paths);
        _clients.Add(client);
        await client.SendAsync(command, _limit.Token);
        return client;
    }

    // Connects the given number of clients one after the other, each sending the command.
    public async Task<List<ChannelClient>> SendManyAsync(HostPaths paths, string command, int count)
    {
        List<ChannelClient> sent = [];
        for (int index = 0; index < count; index++)
        {
            sent.Add(await SendAsync(paths, command));
        }

        return sent;
    }

    public async ValueTask DisposeAsync()
    {
        await _limit.CancelAsync();
        foreach (ChannelClient client in _clients)
        {
            await client.DisposeAsync();
        }

        _limit.Dispose();
    }
}
