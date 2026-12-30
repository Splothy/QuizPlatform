using Application.Administration;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Editor;
using Domain.Categories;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Administration;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

public sealed class LibraryQueries(ApplicationDbContext db, ICurrentAccount actor, PublicationAccess access,
    TimeProvider clock) : ILibraryQueries
{
    public async Task<object> CategoriesAsync(CancellationToken token)
        => await db.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new { id = c.Id.Value, c.Name }).ToListAsync(token);

    public async Task<DraftResult> DraftAsync(Guid id, CancellationToken token)
    {
        // Categories, revision and payload must describe the same saved document.
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        var quiz = await db.Quizzes.AsNoTracking().Include(q => q.QuizCategories)
            .SingleOrDefaultAsync(q => q.Id == new QuizId(id) && q.DeletedAt == null &&
                (q.OwnerId == actor.Id || actor.IsAdministrator), token) ?? throw EditorException.Missing();
        var work = await db.QuizWorkspaces.AsNoTracking().SingleOrDefaultAsync(w => w.QuizId == quiz.Id, token);
        var doc = await DocumentCodec.CurrentAsync(db, quiz, work, token);
        await tx.CommitAsync(token);
        return new(id, work?.Revision ?? 0, work?.PublishedId, doc);
    }

    public async Task<object> MineAsync(ListOptions options, bool trash, Guid? quizId, CancellationToken token)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        var owner = actor.Id;
        var owned = db.Quizzes.Where(q => q.OwnerId == owner);
        // Quotas cover all folders, including the recoverable trash, regardless of search and pagination.
        var usage = await (from u in db.Users
                           from defaults in db.PlatformSettings
                           where u.Id == owner
                           select new
                           {
                               quizLimit = u.QuizLimit ?? defaults.QuizLimit,
                               questionLimit = u.QuestionLimit ?? defaults.QuestionLimit,
                               limitBytes = (u.StorageMb ?? defaults.StorageMb) * 1048576L,
                               usedBytes = db.MediaAssets.Where(a => a.OwnerId == owner).Sum(a => a.SizeBytes)
                                   + db.QuizImages.Where(i => i.Quiz!.OwnerId == owner).Sum(i => i.SizeBytes),
                               active = owned.Count(q => q.DeletedAt == null),
                               trashed = owned.Count(q => q.DeletedAt > cutoff)
                           }).SingleAsync(token);
        var sources = access.Visible(true);
        var query = from q in db.Quizzes.AsNoTracking()
                    join w in db.QuizWorkspaces on q.Id equals w.QuizId into work
                    from w in work.DefaultIfEmpty()
                    join v in db.QuizVersions on w.PublishedId equals v.Id into versions
                    from v in versions.DefaultIfEmpty()
                    where q.OwnerId == actor.Id && (trash ? q.DeletedAt > cutoff : q.DeletedAt == null)
                    select new { Quiz = q, Work = w, Version = v, Title = w.DisplayTitle ?? q.Title };
        if (quizId.HasValue) query = query.Where(x => x.Quiz.Id == new QuizId(quizId.Value));
        if (options.Search?.Trim() is { Length: > 0 } term)
            query = query.Where(x => x.Title.ToLower().Contains(term.ToLowerInvariant()));
        int? total = !quizId.HasValue && string.IsNullOrWhiteSpace(options.Search) ? (trash ? usage.trashed : usage.active) : null;
        var page = await (options.Descending ? query.OrderByDescending(x => x.Title) : query.OrderBy(x => x.Title))
            .ThenBy(x => x.Quiz.Id).Select(x => new
            {
                id = x.Quiz.Id.Value, x.Title, x.Quiz.IsDraft, hasUnpublishedChanges = x.Work == null || x.Work.Draft != null,
                x.Quiz.DeletedAt, x.Quiz.IsBlocked, x.Quiz.IsHidden,
                x.Quiz.ReviewRequestedAt, x.Quiz.UpdatedAt,
                revision = x.Work == null ? 0 : x.Work.Revision,
                questionCount = x.Work == null ? x.Quiz.Questions.Count : x.Work.QuestionCount,
                visibility = x.Version == null ? "private" : x.Version.Visibility,
                allowCopy = x.Version != null && x.Version.AllowCopy, x.Work!.PublishedId,
                x.Work!.SourceTitle, x.Work!.SourceAuthor, x.Version!.CoverId,
                sourceId = x.Work.SourceId != null && sources.Any(v => v.QuizId == x.Work.SourceId)
                    ? x.Work.SourceId.Value : (Guid?)null
            }).PageAsync(options, token, total);
        return new { page.Items, page.Total, page.PageNumber, page.PageSize, usage };
    }

    public async Task<object> CatalogAsync(ListOptions options, Guid[] categoryId, int? min, int? max,
        bool untimed, Guid? viewer, bool saved, Guid[] quizIds, CancellationToken token)
    {
        if (min < 0 || max < 0 || min > max || untimed && (min != null || max != null))
            throw EditorException.Invalid("Invalid duration range.");
        var rows = access.Cards(false);
        if (saved)
        {
            if (viewer == null) throw new EditorException(401, "Sign in to see your bookmarks.");
            rows = rows.Where(x => db.QuizBookmarks.Any(b => b.AccountId == viewer && b.QuizId == x.Version.QuizId));
        }
        if (quizIds.Length > 0)
        {
            var ids = quizIds.Select(id => new QuizId(id)).ToArray();
            rows = rows.Where(x => ids.Contains(x.Version.QuizId));
        }
        if (categoryId.Length > 0) rows = rows.Where(x => x.Version.CategoryIds.Any(id => categoryId.Contains(id)));
        if (min.HasValue) rows = rows.Where(x => x.Version.DurationSeconds > (min.Value - 1L) * 60L);
        if (max.HasValue) rows = rows.Where(x => x.Version.DurationSeconds <= max.Value * 60L);
        if (untimed) rows = rows.Where(x => x.Version.DurationSeconds == null);
        const int lookupLimit = 256;
        int? matchCount = null;
        if (options.Search?.Trim() is { Length: > 0 } search)
        {
            var term = search.ToLowerInvariant();
            var categories = await db.Categories.Where(c => c.Name.ToLower().Contains(term)).Select(c => c.Id).ToListAsync(token);
            var matches = categories.Select(c => c.Value).ToArray();
            rows = rows.Where(x => x.Version.Title.ToLower().Contains(term) ||
                x.Version.Description.ToLower().Contains(term) || x.Nickname.ToLower().Contains(term) ||
                x.Version.CategoryIds.Any(id => matches.Contains(id)));
            // Keep a bounded sample of publication IDs. For a narrow search this replaces the
            // count query and a second scan of all text fields. Recheck access when reading cards.
            var sample = await rows.Select(x => x.Version.Id).Take(lookupLimit + 1).ToArrayAsync(token);
            if (sample.Length <= lookupLimit)
            {
                matchCount = sample.Length;
                rows = access.Cards(false).Where(x => sample.Contains(x.Version.Id));
            }
        }
        // Count each player once per quiz across versions and runs.
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-7);
        var total = matchCount ?? await rows.CountAsync(token);
        var activity = db.Participants.Where(p => p.LastCompletion >= cutoff);
        // A selective search can use the (quiz_id, last_completion) index. For a full
        // catalogue a single pass is cheaper than thousands of per-quiz lookups.
        var recent = activity.Select(p => new { p.QuizId, p.PlayerId }).Distinct()
            .GroupBy(p => p.QuizId).Select(g => new { QuizId = g.Key, Count = g.Count() });
        var ranked = total <= lookupLimit
            ? rows.Select(x => new
            {
                x.Version, x.Nickname,
                Popularity = activity.Where(p => p.QuizId == x.Version.QuizId).GroupBy(p => p.QuizId)
                    .Select(g => g.Select(p => p.PlayerId).Distinct().Count()).FirstOrDefault()
            })
            : from x in rows
              join a in recent on x.Version.QuizId equals a.QuizId into counts
              from a in counts.DefaultIfEmpty()
              select new { x.Version, x.Nickname, Popularity = (int?)a.Count ?? 0 };
        return await ranked.OrderByDescending(x => x.Popularity).ThenBy(x => x.Version.QuizId).Select(x => new
        {
            id = x.Version.QuizId.Value, x.Version.Title, x.Version.Description, x.Nickname, x.Version.CategoryIds,
            x.Version.CoverId, x.Version.QuestionCount, x.Version.DurationSeconds, x.Version.AllowCopy, x.Popularity,
            bookmarked = viewer != null && db.QuizBookmarks.Any(b => b.AccountId == viewer && b.QuizId == x.Version.QuizId)
        }).PageAsync(options, token, total);
    }

    public async Task<object> PageAsync(Guid id, Guid? viewer, CancellationToken token)
    {
        var quizId = new QuizId(id);
        var query = access.Visible(true).Where(v => v.QuizId == quizId);
        if (viewer.HasValue && (actor.IsAdministrator || await db.Quizzes
                .AnyAsync(q => q.Id == quizId && q.OwnerId == viewer && q.DeletedAt == null, token)))
            query = db.QuizVersions.Where(v => v.QuizId == quizId &&
                db.QuizWorkspaces.Any(w => w.PublishedId == v.Id && w.QuizId == quizId) &&
                db.Quizzes.Any(q => q.Id == quizId && q.DeletedAt == null));
        var card = await (from v in query
                          join w in db.QuizWorkspaces on v.Id equals w.PublishedId
                          join q in db.Quizzes on v.QuizId equals q.Id
                          join author in db.Users on q.OwnerId equals author.Id
                          select new
                          {
                              versionId = v.Id, v.Title, v.Description, v.CategoryIds, v.Visibility, v.AllowCopy,
                              v.CoverId, v.DurationSeconds, v.QuestionCount, v.MaxPoints, v.Variant, author.Nickname,
                              w.SourceId, w.SourceTitle, w.SourceAuthor,
                              bookmarked = viewer != null && db.QuizBookmarks.Any(b => b.AccountId == viewer && b.QuizId == q.Id)
                          }).SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        var showSource = card.SourceId != null && await access.Visible(true).AnyAsync(v => v.QuizId == card.SourceId, token);
        return new
        {
            id, card.versionId, card.Title, card.Description, card.CategoryIds, card.Visibility, card.AllowCopy,
            card.CoverId, card.DurationSeconds, card.QuestionCount, card.MaxPoints, card.Variant, card.Nickname,
            card.bookmarked, card.SourceTitle, card.SourceAuthor, sourceId = showSource ? card.SourceId!.Value : (Guid?)null
        };
    }

    public async Task<object> DuplicatePreviewAsync(Guid id, CancellationToken token)
    {
        var version = await access.Visible(true).Where(v => v.QuizId == new QuizId(id))
            .SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        if (!version.AllowCopy) throw new EditorException(403, "Copying disabled.");
        var limit = await db.Users.Where(u => u.Id == actor.Id).Select(u => u.QuestionLimit).SingleAsync(token)
                    ?? await db.PlatformSettings.Select(s => s.QuestionLimit).SingleAsync(token);
        var doc = DocumentCodec.Published(version);
        return new
        {
            versionId = version.Id, limit, doc.Title,
            questions = doc.Questions!.Select(q => new { q.Id, q.Type, q.Text, q.Image })
        };
    }

    public async Task<object> VersionsAsync(Guid id, CancellationToken token)
    {
        var quizId = new QuizId(id);
        if (!await db.Quizzes.AnyAsync(q => q.Id == quizId && q.DeletedAt == null &&
                (q.OwnerId == actor.Id || actor.IsAdministrator), token)) throw EditorException.Missing();
        return await db.QuizVersions.Where(v => v.QuizId == quizId).OrderByDescending(v => v.PublishedAt)
            .Select(v => new { v.Id, v.Variant, v.PublishedAt, v.QuestionCount, v.MaxPoints, v.DurationSeconds })
            .ToListAsync(token);
    }
}
