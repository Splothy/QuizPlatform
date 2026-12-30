using Domain.Quizzes.Play;

namespace Domain.Quizzes.Live;

public enum Phase { Lobby, Question, Review, Board, Finished, Cancelled }

public sealed class LiveRoom
{
    public Guid Id { get; init; }
    public Guid HostId { get; init; }
    public Guid HostDevice { get; set; }
    public string? HostConnection { get; set; }
    public bool Individual { get; init; }
    public bool LateJoin { get; set; }
    public bool TopFive { get; init; }
    public int Capacity { get; init; }
    public Phase Phase { get; set; }
    public long Revision { get; set; } = 1;
    public int Position { get; set; } = -1;
    public string Layout { get; set; } = "[]";
    public DateTime? StartedAt { get; set; }
    public DateTime? OpenedAt { get; set; }
    public DateTime? Deadline { get; set; }
    public DateTime? PausedAt { get; set; }
    public DateTime? EmptySince { get; set; }
    public DateTime? HostLeft { get; set; }
    public DateTime? NextCheck { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? Reason { get; set; }
    public bool Active => EndedAt == null;

    public void DisconnectHost(DateTime now)
    {
        HostConnection = null;
        HostLeft ??= now;
        if (Phase != Phase.Lobby && Active && Deadline == null) PausedAt ??= now;
    }

    public void ConnectHost(string connection, DateTime now)
    {
        HostConnection = connection;
        HostLeft = null;
        if (PausedAt.HasValue && Phase == Phase.Question)
            OpenedAt = OpenedAt!.Value.Add(now - PausedAt.Value);
        PausedAt = null;
    }

    public void Schedule(IEnumerable<LiveSeat> seats, DateTime now, int otherConnected = 0,
        DateTime? otherLeftAt = null)
    {
        NextCheck = null;
        if (!Active) return;
        void Earlier(DateTime? at)
        {
            if (at != null && (NextCheck == null || at < NextCheck)) NextCheck = at;
        }
        if (Phase == Phase.Lobby)
        {
            if (otherConnected > 0 || seats.Any(s => s.Joined && s.Connection != null)) EmptySince = null;
            else EmptySince ??= now;
            Earlier(otherLeftAt?.AddSeconds(LiveSeat.ReconnectSeconds));
            foreach (var seat in seats.Where(s => s.Joined && s.Connection == null))
                Earlier(seat.LeftAt?.AddSeconds(LiveSeat.ReconnectSeconds));
            Earlier(HostLeft?.AddMinutes(2));
            Earlier(EmptySince?.AddMinutes(15));
        }
        else if (PausedAt != null) Earlier(PausedAt.Value.AddMinutes(5));
        else if (Phase == Phase.Question)
        {
            Earlier(Deadline);
            Earlier(otherLeftAt?.AddSeconds(LiveSeat.ReconnectSeconds));
            foreach (var s in seats.Where(s => s.Joined && !s.Confirmed && s.LeftAt != null))
                if (s.LeftAt!.Value.AddSeconds(LiveSeat.ReconnectSeconds) > now)
                    Earlier(s.LeftAt.Value.AddSeconds(LiveSeat.ReconnectSeconds));
        }
    }
}

public sealed class LiveSeat
{
    public const int ReconnectSeconds = 10;
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RunId { get; init; }
    public Guid PlayerId { get; init; }
    public bool Guest { get; init; }
    public Guid DeviceId { get; set; }
    public required string Name { get; set; }
    public required string PrivateName { get; init; }
    public string[] Avatar { get; set; } = [];
    public bool HasConnected { get; set; }
    public string? Connection { get; set; }
    public DateTime? LeftAt { get; set; }
    public DateTime JoinedAt { get; init; }
    public int FirstQuestion { get; set; }
    public bool Removed { get; set; }
    public bool Blocked { get; set; }
    public bool Excluded { get; set; }
    public bool Joined => !Removed && !Blocked;
    public long Points { get; set; }
    public int Correct { get; set; }
    public int Wrong { get; set; }
    public long TimedMs { get; set; }
    public int TimedCount { get; set; }
    public DateTime ReachedAt { get; set; }
    public bool Confirmed { get; set; }
    public string? Pending { get; set; }
    public string History { get; set; } = "[]";
    public Guid? AttemptId { get; set; }

    public bool Waiting(DateTime now) => Joined && !Confirmed && !(LeftAt?.AddSeconds(ReconnectSeconds) <= now);
    public void Disconnect(DateTime now)
    {
        Connection = null;
        LeftAt ??= now;
    }

    public static LiveSeat[] Rank(IEnumerable<LiveSeat> players) => players.Where(p => !p.Excluded)
        .GroupBy(p => p.Points).OrderByDescending(g => g.Key)
        .SelectMany(group =>
        {
            var useTime = group.All(p => p.TimedCount > 0);
            return group.OrderBy(p => useTime ? (decimal)p.TimedMs / p.TimedCount : 0)
                .ThenBy(p => p.ReachedAt).ThenBy(p => p.JoinedAt).ThenBy(p => p.Id);
        }).ToArray();
}
