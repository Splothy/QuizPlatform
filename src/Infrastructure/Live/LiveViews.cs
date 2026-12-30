using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Play;

namespace Infrastructure.Live;

internal static class LiveViews
{
    public static object Seat(LiveSeat s) => new { s.Id, s.Name, s.Avatar };

    private static object Question(LiveRound game, LiveSeat? player)
    {
        var q = game.Question;
        var show = ShowsContent(q, player == null, game.Room.Individual);
        var choices = (q.Options ?? []).ToDictionary(o => o.Id);
        var options = game.Current.Options;
        var matches = game.Current.Matches;
        if (player != null && game.Room.Individual && game.Doc.Defaults!.ShuffleAnswers &&
            options.Length > 1 && q.Type != "boolean")
        {
            // Derive a stable permutation from the persisted seat and question, without copying the quiz per seat.
            var random = new Random(player.Id.GetHashCode() ^ q.Id.GetHashCode());
            options = [.. options];
            random.Shuffle(options);
            if (matches.Length > 1)
            {
                matches = [.. matches];
                random.Shuffle(matches);
            }
        }
        return new
        {
            q.Id, q.Type, q.Anonymous, q.SingleChoice, text = show ? q.Text : null, image = show ? q.Image : null,
            options = options.Select(id => new { id, text = show ? choices[id].Text : null,
                image = show ? choices[id].Image : null }),
            matches = matches.Select(i => q.Options![i].Match)
        };
    }

    private static bool ShowsContent(Prompt q, bool host, bool individual)
        => host || individual || q.Type is "text" or "order" or "matching";

    public static bool CanRead(Prompt q, bool host, bool individual, Guid assetId)
        => ShowsContent(q, host, individual) &&
            (q.Image?.AssetId == assetId || q.Options?.Any(o => o.Image?.AssetId == assetId) == true);

    private static object Distribution(LiveRound game, bool reveal, Poll? poll)
    {
        var q = game.Question;
        var entries = game.Seats.Select(s => LiveRound.History(s).FirstOrDefault(e => e.Id == q.Id))
            .OfType<Entry>().Where(e => e.Answered).ToArray();
        if (q.Anonymous && entries.Length < 5) return new { total = entries.Length };
        var selection = q.Type is "single" or "boolean" or "multiple" or "poll";
        var counts = selection ? game.Current.Options.Select(id => new
        {
            id, votes = poll != null ? poll.Counts[Array.IndexOf(poll.Options, id)] :
                entries.Count(e => e.Answer!.Selected!.Contains(id))
        }) : null;
        var partial = entries.Count(e => e.Score is { Correct: false, Points: > 0 });
        var correct = entries.Count(e => e.Score?.Correct == true);
        return new
        {
            total = entries.Length, counts, key = reveal && q.Type != "poll" ? AttemptSession.Key(q) : null,
            summary = selection ? null : new { correct, partial, incorrect = entries.Length - correct - partial }
        };
    }

    public static object Render(LiveRound game, LiveSeat? player, DateTime now, Poll? poll = null,
        LiveStandings? standings = null)
        => Render(game.Room, game.Run, game.Version, player, now, standings, game, poll);

    public static object PlayerResults(LiveRoom room, PlayRun run, LiveVersion version, LiveSeat player,
        DateTime now, LiveStandings standings)
        => Render(room, run, version, player, now, standings, null, null);

    private static object Render(LiveRoom r, PlayRun run, LiveVersion version, LiveSeat? player, DateTime now,
        LiveStandings? standings, LiveRound? game, Poll? poll)
    {
        var rules = run.Rules;
        var host = player == null;
        var finished = r.Phase == Phase.Finished;
        var graded = version.MaxPoints > 0;
        var board = graded && rules.ShowBoard;
        var review = r.Phase == Phase.Review || finished;
        var reveal = rules.Reveal == "question" || finished && rules.Reveal is "finish" or "closed";
        var showPersonal = !host && graded && (finished || reveal && r.Phase is Phase.Review or Phase.Board);
        var displayBoard = finished ? board : host ? r.Phase == Phase.Board && r.TopFive && graded :
            board && (r.Phase == Phase.Board || review && !reveal);
        var showPlace = showPersonal && rules.ShowPlace;
        if (standings == null && game != null && (showPlace || displayBoard))
            standings = LiveStandings.Create(game, game.Seats);
        var place = showPlace && standings != null && standings.Places.TryGetValue(player!.Id, out var rank)
            ? rank : (int?)null;
        var questionId = showPersonal && reveal ? standings?.QuestionId ?? game!.Current.Id : (Guid?)null;
        var personal = showPersonal ? new
        {
            player!.Points, maximum = version.MaxPoints, place, podium = place is >= 1 and <= 3,
            correct = reveal ? LiveRound.History(player).LastOrDefault(e => e.Id == questionId)?.Score?.Correct : null,
            attemptId = finished ? player.AttemptId : null,
            counts = finished && rules.ShowCounts ? new { player.Correct, player.Wrong } : null
        } : null;
        var pending = !host && r.Phase == Phase.Question ? LiveRound.Pending(player!) : null;
        return new
        {
            runId = r.Id, phase = r.Phase.ToString().ToLowerInvariant(), r.Revision, serverNow = now,
            host, seatId = player?.Id, capacity = host ? (int?)r.Capacity : null,
            position = r.Position + 1, total = standings?.Total ?? game!.Layout.Length, r.Deadline, r.PausedAt, r.Reason,
            r.LateJoin, r.Individual, version.Title,
            invitation = host && r.Active ? new { run.Code, run.Key } : null,
            lobby = r.Phase == Phase.Lobby ? game?.Seats.Where(s => s.Joined).Select(Seat) : null,
            progress = game != null && host && r.Phase == Phase.Question ? new { game.Answered, game.Total } : null,
            question = game != null && (r.Phase == Phase.Question || host && review) ? Question(game, player) : null,
            saved = pending == null ? null : new { pending.Revision, pending.RequestId, pending.Confirmed, pending.Answer },
            distribution = game != null && host && review ? Distribution(game, reveal, poll) : null,
            personal, board = displayBoard ? standings?.Top : null,
            resultId = finished ? player?.AttemptId : null, thanks = finished && !graded
        };
    }
}
