using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Play;

namespace Infrastructure.Live;

internal sealed record LiveVersion(string Title, long MaxPoints, int Variant);

// One transaction owns the room. Only the shared layout and each player's submitted answers are persisted.
internal sealed class LiveRound(LiveRoom room, PlayRun run, LiveVersion version, LiveContent content, List<LiveSeat> seats)
{
    // Keep non-ASCII answers compact in storage without changing the API serializer.
    internal static readonly JsonSerializerOptions StorageJson = new(AttemptSession.Json)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public bool PartitionHistory => Doc.Questions!.Any(q => q.Type == "text");
    public LiveRoom Room => room;
    public PlayRun Run => run;
    public LiveVersion Version => version;
    public QuizDocument Doc => content.Document;
    public List<LiveSeat> Seats => seats;
    public Entry[] Layout => content.Layout;
    public Entry Current => Layout[room.Position];
    public Prompt Question => Doc.Questions!.Single(q => q.Id == Current.Id);
    // Writes can load only the affected seats and a summary of the rest.
    public (int Total, int Confirmed, bool Waiting)? Others { get; set; }
    public int OtherConnected { get; init; }
    public DateTime? OtherLeftAt { get; init; }
    public int Answered => (Others?.Confirmed ?? 0) + seats.Count(s => s.Joined && s.Confirmed);
    public int Total => (Others?.Total ?? 0) + seats.Count(s => s.Joined);
    public bool AllAnswered(DateTime at) => Answered > 0 && Others?.Waiting != true && !seats.Any(s => s.Waiting(at));
    public static Entry? Pending(LiveSeat s) => s.Pending == null ? null :
        JsonSerializer.Deserialize<Entry>(s.Pending, AttemptSession.Json);
    public static Entry[] History(LiveSeat s) => JsonSerializer.Deserialize<Entry[]>(s.History, AttemptSession.Json)!;

    public void Open(DateTime now)
    {
        if (room.Phase == Phase.Lobby)
        {
            // A seat removed in the lobby never started an attempt.
            foreach (var absent in seats.Where(s => !s.Joined))
            {
                absent.FirstQuestion = Layout.Length;
                absent.Excluded = true;
            }
        }
        room.Position++;
        room.Phase = Phase.Question;
        room.Revision++;
        room.StartedAt ??= now;
        room.OpenedAt = now;
        var seconds = Question.Time(Doc.Defaults!);
        room.Deadline = seconds > 0 ? now.AddSeconds(seconds) : null;
        foreach (var s in seats)
        {
            s.Pending = null;
            s.Confirmed = false;
        }
    }

    public bool Submit(LiveSeat seat, AnswerInput input, DateTime now)
    {
        var entry = Pending(seat) ?? new Entry { Id = Current.Id, PollId = Current.PollId };
        if (entry.RequestId == input.RequestId && input.QuestionId == entry.Id) return false;
        var q = Question;
        var clear = q.Type is not ("poll" or "single" or "boolean") && AttemptSession.ClearDraft(input);
        AttemptSession.Validate(input, q, entry, Doc.Defaults!, clear);
        if (q.Type == "poll" && !input.Confirm) throw EditorException.Invalid("Submit a confirmed vote.");
        entry.Answer = q.Anonymous || clear ? null : input.Answer;
        entry.RequestId = input.RequestId;
        entry.Revision++;
        entry.ElapsedMs = Elapsed(now);
        entry.Confirmed = input.Confirm || q.Type is "boolean" or "single";
        seat.Confirmed = entry.Confirmed;
        seat.Pending = JsonSerializer.Serialize(entry, StorageJson);
        return true;
    }

    private long Elapsed(DateTime at) => Math.Max(0, (at - room.OpenedAt!.Value).Ticks / TimeSpan.TicksPerMillisecond);

    public void Grade(DateTime at)
    {
        Others = null;
        var q = Question;
        var defaults = Doc.Defaults!;
        var seconds = q.Time(defaults);
        var elapsed = Elapsed(at);
        foreach (var seat in seats)
        {
            if (seat.FirstQuestion > room.Position) continue;
            var entry = Pending(seat) ?? new Entry { Id = q.Id, PollId = Current.PollId };
            if (!entry.Confirmed) entry.ElapsedMs = elapsed;
            if (q.Type != "poll")
            {
                var scoreTime = entry.Confirmed || !run.Rules.Game ? entry.ElapsedMs : seconds * 1000L;
                var score = entry.Answer == null ? new AnswerScore(false, 0, q.MaxPoints(defaults)) :
                    AnswerScoring.Evaluate(q, defaults, entry.Answer, scoreTime, run.Rules.Game);
                entry.Score = score;
                if (score.Correct == true) seat.Correct++;
                else if (entry.Answer != null) seat.Wrong++;
                if (score.Points > 0)
                {
                    seat.Points += score.Points;
                    seat.ReachedAt = entry.Confirmed ? room.OpenedAt!.Value.AddMilliseconds(entry.ElapsedMs) : at;
                }
                if (seconds > 0)
                {
                    seat.TimedCount++;
                    seat.TimedMs += entry.ElapsedMs;
                }
            }
            seat.History = JsonSerializer.Serialize(History(seat).Append(entry), StorageJson);
            seat.Pending = null;
        }
        room.Deadline = null;
        room.Phase = Phase.Review;
        room.Revision++;
        if (room.HostConnection == null) room.PausedAt = at;
    }
}
