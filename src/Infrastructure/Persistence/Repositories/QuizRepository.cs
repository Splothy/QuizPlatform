using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Domain.Quizzes;
using Infrastructure.Administration;
using Infrastructure.Editor;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizRepository(ApplicationDbContext context, ICurrentAccount account,
    QuizWriteGuard guard, AdminAudit audit, TimeProvider clock) : IQuizRepository, IQuizQueries
{
    private IQueryable<Quiz> Accessible => context.Quizzes.Where(q =>
        q.DeletedAt == null && (account.IsAdministrator || q.OwnerId == account.Id));

    public async Task<IReadOnlyList<QuizListItem>> GetAllAsync(CancellationToken cancellationToken)
        => await QuizzesWithCategories()
            .OrderBy(quiz => quiz.Title)
            .Select(quiz => new QuizListItem(quiz, quiz.Questions.Count))
            .ToListAsync(cancellationToken);

    public async Task<Option<Quiz>> GetByIdAsync(QuizId id, CancellationToken cancellationToken)
    {
        var quiz = await QuizzesWithCategories()
            .Include(item => item.Questions)
            .ThenInclude(question => question.Answers)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return quiz ?? Option<Quiz>.None;
    }

    private IQueryable<Quiz> QuizzesWithCategories()
        => Accessible.AsNoTracking().Where(q => !context.QuizWorkspaces.Any(w => w.QuizId == q.Id))
            .Include(quiz => quiz.QuizCategories)
            .ThenInclude(link => link.Category);

    public async Task<Option<Quiz>> GetByTitleAsync(Guid ownerId, string title, CancellationToken cancellationToken)
    {
        var quiz = await context.Quizzes.AsNoTracking()
            .SingleOrDefaultAsync(item => item.OwnerId == ownerId && item.Title == title, cancellationToken);

        return quiz ?? Option<Quiz>.None;
    }

    public async Task<bool> TryAddAsync(Quiz quiz, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await guard.CheckCreationAsync(quiz, cancellationToken);
        DocumentCodec.EncodeForWrite(DocumentCodec.FromLegacy(quiz, quiz.Questions));
        context.Quizzes.Add(quiz);
        audit.Record("quiz.create", quiz.Id.Value);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsTitleConflict(exception))
        {
            context.Quizzes.Remove(quiz);
            return false;
        }
    }

    public async Task<Option<Quiz>> GetForUpdateAsync(QuizId id, CancellationToken cancellationToken)
    {
        if (!await guard.LockEditableAsync(id, cancellationToken) ||
            await context.QuizWorkspaces.AnyAsync(w => w.QuizId == id, cancellationToken)) return Option<Quiz>.None;
        var quiz = await Accessible.Include(item => item.QuizCategories)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return quiz ?? Option<Quiz>.None;
    }

    public async Task<bool> TrySaveUpdateAsync(Quiz quiz, CancellationToken cancellationToken)
    {
        DocumentCodec.EncodeForWrite(await DocumentCodec.CurrentAsync(context, quiz, null, cancellationToken));
        audit.Record("quiz.update", quiz.Id.Value);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsTitleConflict(exception))
        {
            return false;
        }
    }

    public async Task<bool> CanUploadAsync(QuizId id, CancellationToken cancellationToken)
        => await guard.LockEditableAsync(id, cancellationToken) &&
           !await context.QuizWorkspaces.AnyAsync(w => w.QuizId == id, cancellationToken);

    public async Task<bool> SaveQuizImageAsync(QuizImage quizImage, CancellationToken cancellationToken)
    {
        await guard.CheckStorageAsync(quizImage, cancellationToken);
        context.QuizImages.Add(quizImage);
        audit.Record("image.upload", quizImage.QuizId.Value, quizImage.Id.ToString());
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(QuizId id, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await guard.LockEditableAsync(id, cancellationToken)) return false;
        var quiz = await Accessible.SingleAsync(q => q.Id == id, cancellationToken);
        // Moderators must use the moderation endpoint with a reason and notification.
        if (quiz.OwnerId != account.Id) return false;
        quiz.MoveToTrash(clock.GetUtcNow().UtcDateTime);
        audit.Record("quiz.trash", id.Value);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static bool IsTitleConflict(DbUpdateException exception)
        => exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_quizzes_owner_id_title"
        };
}
