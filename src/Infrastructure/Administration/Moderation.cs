using Application.Administration;
using Application.Common.Interfaces.Services;
using Domain.Accounts;
using Domain.Administration;
using Domain.Quizzes;
using Infrastructure.Editor;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class Moderation(ApplicationDbContext db, ICurrentAccount actor, AdminAudit audit,
    UserAdministration users, TimeProvider clock, QuizEditor editor) : IModeration
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Guid> SubmitAsync(ReportInput input, CancellationToken token)
    {
        if ((input.QuizId == null) == (input.UserId == null) ||
            input.Reason is not ("errors" or "abuse" or "spam" or "copyright" or "fraud" or "images" or "other") ||
            input.Reason == "other" && string.IsNullOrWhiteSpace(input.Comment))
            throw AdminException.Invalid("Provide one target, a reason, and a comment for other.");

        var quizId = input.QuizId is { } id ? new QuizId(id) : null;
        if (quizId != null)
        {
            var now = Now;
            var visible = from q in db.Quizzes
                          join u in db.Users on q.OwnerId equals u.Id
                          where q.Id == quizId && !q.IsDraft && !q.IsHidden && !q.IsBlocked && q.DeletedAt == null
                              && u.DeletedAt == null && !(u.BlockQuizzes && u.BlockedUntil > now)
                              && (!db.QuizWorkspaces.Any(w => w.QuizId == q.Id) ||
                                  db.QuizWorkspaces.Any(w => w.QuizId == q.Id &&
                                      db.QuizVersions.Any(v => v.Id == w.PublishedId && v.Visibility == "public")))
                          select q.Id;
            if (!await visible.AnyAsync(token)) throw AdminException.Missing();
        }
        else if (!await db.Users.AnyAsync(u => u.Id == input.UserId && u.DeletedAt == null && u.EmailConfirmed, token))
            throw AdminException.Missing();

        var report = new Report
        {
            AuthorId = actor.Id, QuizId = quizId, UserId = input.UserId, Reason = input.Reason,
            Comment = input.Comment?.Trim(), CreatedAt = Now
        };
        db.Reports.Add(report);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e))
        {
            throw AdminException.Conflict("An active report already exists.");
        }
        return report.Id;
    }

    public async Task<object> ListAsync(ListOptions options, bool closed, CancellationToken token)
    {
        var query = db.Reports.AsNoTracking().Where(r => (r.ClosedAt != null) == closed);
        // A moderator must not see the reporter's identity or comment on their own content.
        if (!actor.IsSuperAdmin)
            query = query.Where(r => r.UserId != actor.Id &&
                !db.Quizzes.Any(q => q.Id == r.QuizId && q.OwnerId == actor.Id));
        else
            query = query.Where(r => r.UserId != actor.Id);
        if (options.Search?.Trim() is { Length: > 0 } search)
            query = query.Where(r => r.Reason.Contains(search) || r.Comment != null && r.Comment.Contains(search));
        var blockable = from u in db.Users
                        join link in db.UserRoles on u.Id equals link.UserId
                        join role in db.Roles on link.RoleId equals role.Id
                        where u.Id != actor.Id && u.DeletedAt == null &&
                              (role.Name == AccountRoles.User || actor.IsSuperAdmin && role.Name == AccountRoles.Admin)
                        select u.Id;
        var rows = query.Select(r => new
        {
            Row = r,
            Owner = r.UserId ?? db.Quizzes.Where(q => q.Id == r.QuizId).Select(q => q.OwnerId).FirstOrDefault(),
            Active = r.QuizId != null
                ? db.Reports.Count(x => x.QuizId == r.QuizId && x.ClosedAt == null)
                : db.Reports.Count(x => x.UserId == r.UserId && x.ClosedAt == null)
        });
        var sorted = rows.OrderByDescending(x => x.Active);
        return await (options.Descending ? sorted.ThenByDescending(x => x.Row.CreatedAt) : sorted.ThenBy(x => x.Row.CreatedAt))
            .ThenBy(x => x.Row.Id).Select(x => new
            {
                x.Row.Id, x.Row.AuthorId, x.Row.UserId, quizId = x.Row.QuizId == null ? (Guid?)null : x.Row.QuizId.Value,
                x.Row.Reason, x.Row.Comment, x.Row.CreatedAt, x.Row.ClosedAt, x.Row.Decision, x.Active,
                nickname = db.Users.Where(u => u.Id == x.Owner).Select(u => u.Nickname).FirstOrDefault(),
                title = db.Quizzes.Where(q => q.Id == x.Row.QuizId).Select(q => q.Title).FirstOrDefault(),
                canBlockUser = !closed && blockable.Contains(x.Owner),
                canModerateQuiz = !closed && db.Quizzes.Any(q => q.Id == x.Row.QuizId && q.DeletedAt == null),
                canBlockQuiz = !closed && db.Quizzes.Any(q => q.Id == x.Row.QuizId && q.DeletedAt == null && !q.IsBlocked)
            }).PageAsync(options, token);
    }

    private async Task<Quiz> LockQuizAsync(Guid id, CancellationToken token)
        => await db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token) ?? throw AdminException.Missing();

    private void Notify(Guid id, string text, QuizId? quiz = null) => db.Notices.Add(UserNotice.New(id, text, Now, quiz));

    public async Task ReviewAsync(Guid id, bool withdraw, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var quiz = await LockQuizAsync(id, token);
        if (quiz.OwnerId != actor.Id || quiz.DeletedAt != null) throw AdminException.Missing();
        if (!quiz.IsBlocked || (quiz.ReviewRequestedAt != null) != withdraw)
            throw AdminException.Conflict("Review is not available.");
        if (withdraw) quiz.DecideReview(false);
        else quiz.RequestReview(Now);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task DecideAsync(Guid id, Decision input, bool isReport, CancellationToken token)
    {
        if (!actor.IsAdministrator) throw AdminException.Forbidden();
        await using var tx = await db.Database.BeginTransactionAsync(token);
        Report? report = null;
        if (isReport)
        {
            report = await db.Reports.FromSqlInterpolated($"SELECT * FROM reports WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(token) ?? throw AdminException.Missing();
            if (report.ClosedAt != null) throw AdminException.Conflict("Report already closed.");
        }

        var quizId = isReport ? report!.QuizId?.Value : id;
        var quiz = quizId.HasValue ? await LockQuizAsync(quizId.Value, token) : null;
        var owner = quiz?.OwnerId ?? report!.UserId!.Value;
        if (owner == actor.Id && (!actor.IsSuperAdmin || quiz == null))
            throw AdminException.Forbidden();
        if (input.Action == "blockUser" && isReport && input.Block != null)
        {
            await users.BlockAsync(owner, input.Block with { Reason = input.Reason }, token);
        }
        else if (!isReport || input.Action != "dismiss")
        {
            if (quiz == null)
            {
                if (input.Action != "warn") throw AdminException.Invalid("Invalid account action.");
                Notify(owner, $"Попередження адміністратора. {input.Reason}");
            }
            else
            {
                var message = Apply(quiz, input.Action, isReport);
                if (input.Action == "approve") await editor.PublishReviewedAsync(quiz, token);
                if (input.Action == "block")
                    await db.QuizWorkspaces.Where(w => w.SourceId == quiz.Id && w.PublishedId != null)
                        .ExecuteUpdateAsync(set => set.SetProperty(w => w.NeedsModeration, true), token);
                await db.QuizWorkspaces.Where(w => w.QuizId == quiz.Id && w.NeedsModeration)
                    .ExecuteUpdateAsync(set => set.SetProperty(w => w.NeedsModeration, false), token);
                Notify(owner, $"«{quiz.Title}». {message} {input.Reason}", quiz.Id);
            }
        }

        if (report != null)
        {
            report.Decision = input.Action;
            report.ClosedAt = Now;
            Notify(report.AuthorId, input.Action == "dismiss"
                ? "Вашу скаргу розглянуто. Порушення не виявлено."
                : "Вашу скаргу розглянуто. Порушення підтверджено.", quiz?.Id);
        }
        audit.Record((isReport ? "report." : "quiz.") + input.Action, id, input.Reason);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    private string Apply(Quiz quiz, string action, bool isReport)
    {
        if (action == "restore" && !isReport)
        {
            if (quiz.DeletedAt == null || quiz.DeletedWithOwner || quiz.DeletedAt <= Now.AddDays(-1))
                throw AdminException.Conflict("Quiz cannot be restored.");
            quiz.Restore();
            return "Квіз відновлено.";
        }
        if (quiz.DeletedAt != null) throw AdminException.Conflict("Quiz is in trash.");
        switch (action)
        {
            case "clear" when !isReport: return "Перевірку завершено.";
            case "warn": return "Попередження адміністратора.";
            case "hide": quiz.Hide(true); return "Квіз приховано з каталогу.";
            case "show" when !isReport: quiz.Hide(false); return "Приховування скасовано.";
            case "block" when !quiz.IsBlocked: quiz.Block(); return "Квіз заблоковано.";
            case "trash": quiz.MoveToTrash(Now); return "Квіз переміщено в кошик.";
            case "approve" or "reject" when !isReport && quiz.ReviewRequestedAt != null:
                quiz.DecideReview(action == "approve");
                return quiz.IsBlocked ? "Перевірку не пройдено." : "Квіз розблоковано.";
            default: throw AdminException.Invalid("Invalid moderation action for this state.");
        }
    }
}
