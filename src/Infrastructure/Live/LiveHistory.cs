using System.IO.Compression;
using System.Text.Json;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Persistence;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Live;

public sealed partial class LiveGame
{
    // The room owns the shared layout. Reports use the same JSON fields as solo attempts.
    private sealed record ResultEntry(Guid Id, Guid? PollId, ResponseInput? Answer, long ElapsedMs, AnswerScore? Score)
    {
        public static ResultEntry From(Entry e) => new(e.Id, e.PollId, e.Answer, e.ElapsedMs, e.Score);
    }

    private sealed record ArchivedAnswer(Guid SeatId, Guid? RequestId, ResultEntry Result);

    // Stable for the lifetime of a room. Part zero is reserved for unsplit and legacy rounds.
    private static int HistoryPart(Guid seatId) => 1 + seatId.ToByteArray()[0] % 8;

    private void ArchiveRound(LiveRound game)
    {
        // Older rooms may have several completed questions in each seat. Drain them on first advance.
        var positions = game.Layout.Select((e, index) => (e.Id, index)).ToDictionary(x => x.Id, x => x.index);
        var split = game.PartitionHistory;
        var rounds = new Dictionary<(int Part, int Position), List<ArchivedAnswer>>();
        foreach (var seat in game.Seats)
        {
            var part = split ? HistoryPart(seat.Id) : 0;
            foreach (var entry in LiveRound.History(seat))
            {
                var key = (part, positions[entry.Id]);
                if (!rounds.TryGetValue(key, out var answers)) rounds[key] = answers = [];
                answers.Add(new(seat.Id, entry.RequestId, ResultEntry.From(entry)));
            }
            seat.History = "[]";
        }
        foreach (var ((part, position), answers) in rounds)
        {
            using var buffer = new MemoryStream();
            using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(stream, answers, LiveRound.StorageJson);
            db.LiveAnswerBatches.Add(new() { RunId = game.Room.Id, Part = part, Position = position, Payload = buffer.ToArray() });
        }
    }

    private static ArchivedAnswer[] Decode(byte[] payload)
    {
        using var buffer = new MemoryStream(payload, writable: false);
        using var stream = new BrotliStream(buffer, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<ArchivedAnswer[]>(stream, AttemptSession.Json)!;
    }

    private async Task<bool> ReplayedAsync(LiveRound game, LiveSeat seat, AnswerInput input, CancellationToken token)
    {
        if (LiveRound.History(seat).Any(e => e.Id == input.QuestionId && e.RequestId == input.RequestId)) return true;
        if (!game.Room.Active) return false;
        var position = Array.FindIndex(game.Layout, e => e.Id == input.QuestionId);
        if (position < 0 || position >= game.Room.Position) return false;
        var part = HistoryPart(seat.Id);
        var payload = await db.LiveAnswerBatches.Where(b => b.RunId == game.Room.Id && b.Position == position &&
                (b.Part == 0 || b.Part == part))
            .Select(b => b.Payload).SingleOrDefaultAsync(token);
        return payload != null && Decode(payload).Any(a => a.SeatId == seat.Id && a.RequestId == input.RequestId);
    }

    private static async Task ReadHistoryAsync(IQueryable<LiveAnswerBatch> batches,
        Dictionary<Guid, List<ResultEntry>> history, CancellationToken token)
    {
        await foreach (var payload in batches.OrderBy(b => b.Position).Select(b => b.Payload)
                           .AsAsyncEnumerable().WithCancellation(token))
        {
            foreach (var answer in Decode(payload))
            {
                if (!history.TryGetValue(answer.SeatId, out var items)) history[answer.SeatId] = items = [];
                items.Add(answer.Result);
            }
        }
    }

    private static string ResultState(LiveSeat seat, Dictionary<Guid, List<ResultEntry>> history)
    {
        // Release decoded text as each player's report is materialized.
        if (!history.Remove(seat.Id, out var items)) items = [];
        var latest = LiveRound.History(seat);
        items.AddRange(latest.Select(ResultEntry.From));
        if (latest.Length > 1)
            seat.History = JsonSerializer.Serialize(latest.TakeLast(1), LiveRound.StorageJson);
        return JsonSerializer.Serialize(items, LiveRound.StorageJson);
    }
}
