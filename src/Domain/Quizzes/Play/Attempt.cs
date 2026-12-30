using Domain.Quizzes.Editor;

namespace Domain.Quizzes.Play;

public sealed class Attempt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RunId { get; init; }
    public Guid ParticipantId { get; init; }
    public Guid PlayerId { get; init; }
    public Guid Scope { get; init; }
    public Guid DeviceId { get; init; }
    public Guid TabId { get; set; }
    public long Epoch { get; set; } = 1;
    public Guid RequestId { get; init; }
    public required PlayRules Rules { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime LastSeen { get; set; }
    public DateTime? Deadline { get; set; }
    public DateTime? NextCheck { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool Repeat { get; init; }
    public bool Summarized { get; set; }
    public int Position { get; set; }
    public DateTime QuestionStart { get; set; }
    public long Points { get; set; }
    public int Correct { get; set; }
    public required string State { get; set; }

    public DateTime? TestDeadline(PlayRun run)
    {
        var end = Deadline;
        if (run.ClosesAt is { } close)
        {
            var cutoff = !Rules.AllowFinish ? close : Deadline ?? close.AddMinutes(Rules.GraceMinutes);
            if (end == null || cutoff < end) end = cutoff;
        }
        return end;
    }

    public DateTime EndBy(PlayRun run)
    {
        var offline = LastSeen.AddMinutes(15);
        return TestDeadline(run) is { } end && end < offline ? end : offline;
    }
}

public sealed class Entry
{
    public Guid Id { get; init; }
    public Guid[] Options { get; init; } = [];
    public int[] Matches { get; init; } = [];
    public Guid? PollId { get; init; }
    public ResponseInput? Answer { get; set; }
    public Guid? RequestId { get; set; }
    public long Revision { get; set; }
    public bool Confirmed { get; set; }
    public long ElapsedMs { get; set; }
    public AnswerScore? Score { get; set; }
    public bool Answered => Answer != null || (PollId.HasValue && Confirmed);
}

// One durable summary per participant, scope and variant. Attempt details expire separately.
public sealed class Participant
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required QuizId QuizId { get; init; }
    public Guid Scope { get; init; }
    public int Variant { get; init; }
    public Guid PlayerId { get; init; }
    public bool Guest { get; init; }
    public required string Name { get; init; }
    public required string PrivateName { get; init; }
    // Only calendar days are needed for distinct players across arbitrary ranges.
    public DateOnly[] ActiveDays { get; set; } = [];
    public int Started { get; set; }
    public int Extra { get; set; }
    public int Completed { get; set; }
    public long TotalPoints { get; set; }
    public long Maximum { get; init; }
    public int Graded { get; init; }
    public DateTime? LastCompletion { get; set; }
    public long Points { get; set; }
    public int Correct { get; set; }
    public long DurationTicks { get; set; }
    public DateTime? BestAt { get; set; }
    public int? LivePlace { get; set; }
    public int? LiveWrong { get; set; }
    public long? LiveAverageMs { get; init; }
    // At most one attempt per player can still be active when an invitation expires.
    public Guid? LateAttemptId { get; set; }
    public DateTime? LateFinishedAt { get; set; }
    public long? LatePoints { get; set; }
    public long FinishOrder { get; set; }

    public void MarkActive(DateTime started)
    {
        var day = DateOnly.FromDateTime(started);
        if (ActiveDays.Length == 0 || ActiveDays[^1] != day && !ActiveDays.Contains(day))
            ActiveDays = [.. ActiveDays, day];
    }

    public void Record(Attempt attempt, DateTime finished, long order)
    {
        Completed++;
        TotalPoints += attempt.Points;
        if (attempt.ExpiresAt <= finished)
        {
            LateAttemptId = attempt.Id;
            LateFinishedAt = finished;
            LatePoints = attempt.Points;
        }
        if (LastCompletion == null || finished > LastCompletion) LastCompletion = finished;
        var duration = (finished - attempt.StartedAt).Ticks;
        if (BestAt != null && (Points > attempt.Points || Points == attempt.Points &&
            (DurationTicks < duration || DurationTicks == duration && BestAt <= finished))) return;
        Points = attempt.Points;
        Correct = attempt.Correct;
        DurationTicks = duration;
        BestAt = finished;
        FinishOrder = order;
    }
}
