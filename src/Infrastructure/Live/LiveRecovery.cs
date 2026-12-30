using Application.Quizzes.Editor;
using Domain.Quizzes.Live;
using Microsoft.EntityFrameworkCore.Storage;

namespace Infrastructure.Live;

public sealed partial class LiveGame
{
    // All callers already own the room queue. Finish a missed disconnect in a separate
    // transaction before processing a command, even if that command will be rejected.
    private async Task<IDbContextTransaction> BeginWriteAsync(Guid id, CancellationToken token)
    {
        if (signal.Pending(id)) await ReconcileAsync(id, false, token);
        return await db.Database.BeginTransactionAsync(token);
    }

    private async Task ReconcileAsync(Guid id, bool restarting, CancellationToken token)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(token);
            var game = await LoadAsync(id, token, restarting: restarting, lost: signal.Disconnections(id));
            if (game.Room.Active || db.ChangeTracker.HasChanges()) await CommitAsync(game, token);
        }
        catch (EditorException e) when (e.Status == 404) { /* Purged during cleanup. */ }
        finally { db.ChangeTracker.Clear(); }
        signal.Recovered(id);
    }

    private static void RestorePresence(LiveRound game, DateTime now, bool restarting,
        Dictionary<string, DateTime>? lost)
    {
        DateTime? LostAt(string? connection) => connection == null ? null :
            restarting ? now : lost!.TryGetValue(connection, out var at) ? at : null;

        if (LostAt(game.Room.HostConnection) is { } host)
        {
            game.Run.HostLosses = (game.Run.HostLosses ?? 0) + 1;
            game.Room.DisconnectHost(host);
        }
        foreach (var seat in game.Seats)
            if (LostAt(seat.Connection) is { } left) seat.Disconnect(left);
    }
}
