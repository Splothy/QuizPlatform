using Application.Common.Interfaces.Services;
using Application.Quizzes.Editor;
using Domain.Categories;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

public sealed class QuizEditor(ApplicationDbContext db, ICurrentAccount actor, PublicationAccess access,
    MediaLibrary media, TimeProvider clock, Infrastructure.Play.PlayRuns runs, Administration.EditorActivity activity) : IQuizEditor
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task BookmarkAsync(SetBookmark command, CancellationToken token)
    {
        var id = new QuizId(command.Id);
        var account = actor.Id;
        if (!command.Saved)
        {
            await db.QuizBookmarks.Where(b => b.AccountId == account && b.QuizId == id).ExecuteDeleteAsync(token);
            return;
        }
        if (!await access.Visible(false).AnyAsync(v => v.QuizId == id, token)) throw EditorException.Missing();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO quiz_bookmarks (account_id, quiz_id)
            VALUES ({account}, {command.Id}) ON CONFLICT DO NOTHING
            """, token);
    }

    private async Task<(int Quizzes, int Questions)> LockAuthorAsync(CancellationToken token)
    {
        activity.Touch();
        var owner = await db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {actor.Id} FOR UPDATE""")
            .AsNoTracking().SingleAsync(token);
        if (!SessionStore.Available(owner, Now)) throw EditorException.Missing();
        var defaults = await db.PlatformSettings.AsNoTracking().SingleAsync(token);
        return (owner.QuizLimit ?? defaults.QuizLimit, owner.QuestionLimit ?? defaults.QuestionLimit);
    }

    private async Task<Quiz> LockDraftAsync(QuizId id, CancellationToken token)
    {
        var quiz = await db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id.Value} FOR UPDATE")
            .Include(q => q.QuizCategories)
            .SingleOrDefaultAsync(q => q.OwnerId == actor.Id && q.DeletedAt == null, token)
            ?? throw EditorException.Missing();
        if (quiz.ReviewRequestedAt != null) throw EditorException.Conflict("Withdraw the review before editing.");
        return quiz;
    }

    private async Task ValidateCategoriesAsync(Guid[] ids, CancellationToken token)
    {
        if (ids.Length == 0) return;
        var rows = await db.Categories.FromSqlInterpolated(
            $"SELECT * FROM categories WHERE id = ANY({ids}) ORDER BY id FOR KEY SHARE").AsNoTracking().ToListAsync(token);
        if (rows.Count != ids.Length) throw EditorException.Invalid("Category no longer exists.");
    }

    private async Task<string> StorageTitleAsync(QuizId id, string title, CancellationToken token)
    {
        if (title.Length == 0) return $"Чернетка {id.Value:N}";
        if (!await db.Quizzes.AnyAsync(q => q.OwnerId == actor.Id && q.Id != id && q.Title == title, token))
            return title;
        // Legacy rows require unique titles per author, including copies and trash.
        return $"Чернетка ({id.Value:N})";
    }

    public async Task<DraftResult> SaveAsync(SaveDraft command, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var limits = await LockAuthorAsync(token);
        var result = await WriteAsync(command, limits, null, token);
        await tx.CommitAsync(token);
        return result;
    }

    private sealed record Source(QuizId Id, string Title, string Author);

    private async Task<DraftResult> WriteAsync(SaveDraft command, (int Quizzes, int Questions) limits,
        Source? source, CancellationToken token)
    {
        var doc = command.Document.Normalize();
        doc = doc with { CategoryIds = doc.CategoryIds!.Order().ToArray() };
        var payload = DocumentCodec.EncodeForWrite(doc);
        var id = command.Id is { } existingId ? new QuizId(existingId) : QuizId.New();
        Quiz quiz;
        QuizWorkspace work;
        var previousCount = 0;
        if (command.Id == null)
        {
            if (await db.Quizzes.CountAsync(q => q.OwnerId == actor.Id && !(q.DeletedAt <= Now.AddDays(-1)), token) >= limits.Quizzes)
                throw EditorException.Conflict("Quiz quota reached, including trash.");
            quiz = Quiz.New(id, "", "", QuizSettings.Empty(), actor.Id);
            db.Quizzes.Add(quiz);
            work = new QuizWorkspace
            {
                QuizId = id, SourceId = source?.Id, SourceTitle = source?.Title, SourceAuthor = source?.Author
            };
            db.QuizWorkspaces.Add(work);
        }
        else
        {
            quiz = await LockDraftAsync(id, token);
            var stored = await db.QuizWorkspaces.SingleOrDefaultAsync(w => w.QuizId == id, token);
            var current = await DocumentCodec.CurrentAsync(db, quiz, stored, token);
            var revision = stored?.Revision ?? 0;
            if (payload == DocumentCodec.Encode(current))
                return new(id.Value, revision, stored?.PublishedId, doc);
            if (command.Revision != revision) throw EditorException.Conflict("Draft changed. Reload before saving.");
            previousCount = current.Questions!.Length;
            work = stored ?? new QuizWorkspace { QuizId = id };
            if (stored == null) db.QuizWorkspaces.Add(work);
            work.Revision = revision + 1;
        }
        if (doc.Questions!.Length > Math.Max(limits.Questions, previousCount))
            throw EditorException.Conflict("Question quota exceeded.");
        await ValidateCategoriesAsync(doc.CategoryIds!, token);
        var rules = doc.Defaults!;
        quiz.UpdateDetails(await StorageTitleAsync(id, doc.Title!, token), doc.Description!,
            QuizSettings.New(rules.Seconds, rules.ShuffleQuestions, rules.ShowAnswers));
        work.DisplayTitle = quiz.Title == doc.Title ? null : doc.Title;
        quiz.SyncCategories(doc.CategoryIds!.Select(value => new CategoryId(value)));
        work.QuestionCount = doc.Questions.Length;
        work.QuestionTypes = CountTypes(doc);
        work.Draft = payload;
        await media.ReplaceLinksAsync(quiz.OwnerId, id, id.Value, doc.Assets(), token);
        await db.SaveChangesAsync(token);
        return new(id.Value, work.Revision, work.PublishedId, doc);
    }

    // Never scan or decompress full quiz documents when an administrator opens a report.
    private static string CountTypes(QuizDocument doc)
        => System.Text.Json.JsonSerializer.Serialize(doc.Questions!.GroupBy(q => q.Type switch
        {
            "single" or "multiple" or "boolean" or "text" or "matching" or "order" or "poll" => q.Type,
            _ => "unfinished"
        }).ToDictionary(g => g.Key, g => g.Count()));

    public async Task<PublishedResult> PublishAsync(PublishDraft command, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        await LockAuthorAsync(token);
        var id = new QuizId(command.Id);
        var quiz = await LockDraftAsync(id, token);
        if (quiz.IsBlocked) throw EditorException.Conflict("Blocked quiz requires review.");
        var result = await PublishLockedAsync(quiz, command, token);
        await tx.CommitAsync(token);
        return result;
    }

    internal async Task PublishReviewedAsync(Quiz quiz, CancellationToken token)
    {
        var work = await db.QuizWorkspaces.SingleOrDefaultAsync(w => w.QuizId == quiz.Id, token);
        if (work?.PublishedId == null || work.Draft == null) return;
        var version = await db.QuizVersions.SingleAsync(v => v.Id == work.PublishedId, token);
        await db.Entry(quiz).Collection(q => q.QuizCategories).LoadAsync(token);
        await PublishLockedAsync(quiz, new(quiz.Id.Value, work.Revision, version.Visibility, version.AllowCopy, true), token);
    }

    private async Task<PublishedResult> PublishLockedAsync(Quiz quiz, PublishDraft command, CancellationToken token)
    {
        var id = quiz.Id;
        var work = await db.QuizWorkspaces.SingleOrDefaultAsync(w => w.QuizId == id, token);
        if ((work?.Revision ?? 0) != command.Revision) throw EditorException.Conflict("Save the latest draft first.");
        var doc = await DocumentCodec.CurrentAsync(db, quiz, work, token);
        var payload = DocumentCodec.EncodeForWrite(doc, PublicationRules.Errors(doc));
        await ValidateCategoriesAsync(doc.CategoryIds!, token);
        if (work == null)
        {
            work = new QuizWorkspace
            {
                QuizId = id, Revision = 0, QuestionCount = doc.Questions!.Length, QuestionTypes = CountTypes(doc)
            };
            db.QuizWorkspaces.Add(work);
        }

        var previous = work.PublishedId == null ? null :
            await db.QuizVersions.SingleAsync(v => v.Id == work.PublishedId, token);
        var variant = 1;
        var allowCopy = command.Visibility != "private" && command.AllowCopy;
        if (previous != null)
        {
            var published = DocumentCodec.Published(previous);
            if (previous.Visibility == command.Visibility && previous.AllowCopy == allowCopy &&
                DocumentCodec.Encode(published) == payload)
                return new(previous.Id, previous.Variant, work.Revision, previous.Visibility, previous.AllowCopy);

            variant = previous.Variant + (DocumentCodec.SameVariant(published, doc) ? 0 : 1);
            // A future run must pin its version until all attempts and detailed reports have expired.
            if (!previous.Retained)
            {
                await media.ReplaceLinksAsync(quiz.OwnerId, id, previous.Id, [], token);
            }
        }

        var version = new QuizVersion
        {
            QuizId = id, Variant = variant, Revision = work.Revision, PublishedAt = Now,
            Visibility = command.Visibility, AllowCopy = allowCopy, CategoryIds = doc.CategoryIds!,
            Title = doc.Title!, Description = doc.Description!, QuestionCount = doc.Questions!.Length,
            MaxPoints = doc.Questions.Sum(q => (long)q.MaxPoints(doc.Defaults!)), DurationSeconds = doc.Duration(),
            CoverId = doc.Cover?.AssetId, Payload = payload
        };
        await runs.PublishAsync(version, doc, previous, token);
        if (previous is { Retained: false }) previous.Payload = null;
        db.QuizVersions.Add(version);
        quiz.MarkPublished();
        work.PublishedId = version.Id;
        work.Draft = null;
        work.Revision++;
        await media.ReplaceLinksAsync(quiz.OwnerId, id, version.Id, doc.Assets(), token);
        if (previous == null) await media.ReplaceLinksAsync(quiz.OwnerId, id, id.Value, doc.Assets(), token);
        await db.SaveChangesAsync(token);
        return new(version.Id, variant, work.Revision, version.Visibility, allowCopy);
    }

    public async Task<DraftResult> DuplicateAsync(DuplicateQuiz command, CancellationToken token)
    {
        var ids = command.QuestionIds;
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var limits = await LockAuthorAsync(token);
        if (ids.Length > limits.Questions) throw EditorException.Conflict("Select fewer questions.");
        var id = new QuizId(command.Id);
        var source = await db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {command.Id} FOR SHARE")
            .AsNoTracking().SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        var version = await access.Visible(true).SingleOrDefaultAsync(v => v.QuizId == id, token)
            ?? throw EditorException.Missing();
        if (!version.AllowCopy) throw new EditorException(403, "Copying disabled.");
        if (version.Id != command.VersionId) throw EditorException.Conflict("Publication changed.");
        var doc = DocumentCodec.Published(version);
        var selected = ids.ToHashSet();
        var questions = doc.Questions!.Where(q => selected.Contains(q.Id)).ToArray();
        if (questions.Length != ids.Length) throw EditorException.Invalid("Unknown question.");
        var author = await db.Users.Where(u => u.Id == source.OwnerId).Select(u => u.Nickname).SingleAsync(token);
        doc = doc with { Questions = questions };
        doc = await media.CopyAsync(doc, source.OwnerId, token);
        var result = await WriteAsync(new(null, 0, doc), limits, new(id, version.Title, author), token);
        await tx.CommitAsync(token);
        return result;
    }
}
