using Domain.Quizzes.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

public sealed class PublicationAccess(ApplicationDbContext db, TimeProvider clock)
{
    public IQueryable<QuizVersion> Visible(bool includeUnlisted) => Cards(includeUnlisted).Select(x => x.Version);

    internal sealed class Card
    {
        public required QuizVersion Version { get; init; }
        public required string Nickname { get; init; }
    }

    internal IQueryable<Card> Cards(bool includeUnlisted)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return from v in db.QuizVersions.AsNoTracking()
               join w in db.QuizWorkspaces on v.Id equals w.PublishedId
               join q in db.Quizzes on w.QuizId equals q.Id
               join u in db.Users on q.OwnerId equals u.Id
               where q.DeletedAt == null && !q.IsBlocked && !q.IsHidden && !q.IsDraft &&
                     u.DeletedAt == null && !(u.BlockQuizzes && u.BlockedUntil > now) &&
                     (v.Visibility == "public" || includeUnlisted && v.Visibility == "unlisted")
               select new Card { Version = v, Nickname = u.Nickname };
    }
}
