using System.Collections.Concurrent;
using Application.Quizzes.Live;
using Microsoft.AspNetCore.SignalR;

namespace Api.Modules;

// Broadcast only public lobby changes and invalidations. Private data stays in authorized HTTP views.
public sealed class LiveBus(IHubContext<LiveHub> hub, ILogger<LiveBus> logger, TimeProvider clock) : ILiveEvents
{
    private readonly ConcurrentDictionary<string, (LiveIdentity Owner, Action Abort)> connections = new();
    public int ConnectionCount => connections.Count;
    internal void Add(LiveIdentity who, HubCallerContext client) => connections[client.ConnectionId] = (who, client.Abort);

    internal bool Remove(string id)
    {
        if (!connections.TryRemove(id, out var data)) return false;
        if (data.Owner.Host) StopProgress(data.Owner.RunId, id);
        return true;
    }

    public async Task CompleteAsync(Guid run, long revision)
    {
        // The transaction already cleared the seats. Skip LeaveAsync during the closing handshake.
        var closing = new List<Action>();
        foreach (var item in connections)
            if (item.Value.Owner.RunId == run && connections.TryRemove(item.Key, out var data))
                closing.Add(data.Abort);
        try { await ChangedAsync(run, revision); }
        finally
        {
            foreach (var close in closing) close();
        }
    }

    public void Disconnect(string connection)
    {
        if (!connections.TryRemove(connection, out var data)) return;
        if (data.Owner.Host) StopProgress(data.Owner.RunId, connection);
        data.Abort();
    }

    public void Revoke(Guid account, Guid? session = null)
    {
        foreach (var item in connections)
            if (item.Value.Owner.PlayerId == account && (session == null || item.Value.Owner.SessionId == session))
                item.Value.Abort(); // A sign-out must still run LeaveAsync and start the grace period.
    }

    public Task LobbyAsync(Guid run, long revision, LobbySeat[] updated, Guid[] removed)
        => SendAsync(hub.Clients.Group(run.ToString()), "Lobby", run, new { runId = run, revision, updated, removed });

    public async Task ChangedAsync(Guid run, long revision, string? hostOnly = null)
    {
        // Discard unsent counters and order any in-flight write before the new state.
        await StopProgress(run, hostOnly);
        var recipients = hostOnly == null ? hub.Clients.Group(run.ToString()) : hub.Clients.Client(hostOnly);
        await SendAsync(recipients, "Changed", run, new { runId = run, revision });
    }

    private async Task SendAsync(IClientProxy recipients, string name, Guid run, object data)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await recipients.SendAsync(name, data, timeout.Token);
        }
        catch (Exception e) { logger.LogWarning(e, "{Event} notification failed for {RunId}.", name, run); }
    }

    private sealed class Window(string host, long revision)
    {
        public string Host => host;
        public long Revision => revision;
        public (int Answered, int Total)? Latest;
        public Task Sending = Task.CompletedTask;
    }

    private readonly Dictionary<Guid, Window> windows = [];

    private Task StopProgress(Guid run, string? host)
    {
        lock (windows)
        {
            if (!windows.TryGetValue(run, out var window) || host != null && window.Host != host)
                return Task.CompletedTask;
            windows.Remove(run);
            return window.Sending;
        }
    }

    // Room mutations are serialized. Send the leading count now and keep only the latest pending pair.
    public Task ProgressAsync(Guid run, long revision, string host, int answered, int total)
    {
        lock (windows)
        {
            if (!connections.TryGetValue(host, out var client) || !client.Owner.Host || client.Owner.RunId != run)
                return Task.CompletedTask;
            if (windows.TryGetValue(run, out var current) && current.Host == host && current.Revision == revision)
            {
                current.Latest = (answered, total);
                return Task.CompletedTask;
            }
            var window = windows[run] = new Window(host, revision);
            window.Sending = SendProgressAsync(run, window, answered, total);
            // The timer must not retain the HTTP request or its scoped services.
            using (ExecutionContext.SuppressFlow()) _ = DrainAsync(run, window);
            return window.Sending;
        }
    }

    private Task SendProgressAsync(Guid run, Window window, int answered, int total)
        => SendAsync(hub.Clients.Client(window.Host), "Progress", run,
            new { runId = run, revision = window.Revision, answered, total });

    private async Task DrainAsync(Guid run, Window window)
    {
        while (true)
        {
            await window.Sending;
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock);
            lock (windows)
            {
                if (windows.GetValueOrDefault(run) != window) return;
                if (window.Latest is not { } latest)
                {
                    windows.Remove(run);
                    return;
                }
                window.Latest = null;
                window.Sending = SendProgressAsync(run, window, latest.Answered, latest.Total);
            }
        }
    }
}
