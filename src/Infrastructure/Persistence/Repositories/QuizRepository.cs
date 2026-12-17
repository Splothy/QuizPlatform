using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Domain.Quizzes;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizRepository(ApplicationDbContext context) : IQuizRepository, IQuizQueries
{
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
        => context.Quizzes.AsNoTracking()
            .Include(quiz => quiz.QuizCategories)
            .ThenInclude(link => link.Category);

    public async Task<Option<Quiz>> GetByTitleAsync(string title, CancellationToken cancellationToken)
    {
        var quiz = await context.Quizzes.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Title == title, cancellationToken);

        return quiz ?? Option<Quiz>.None;
    }

    public async Task<bool> TryAddAsync(Quiz quiz, CancellationToken cancellationToken)
    {
        context.Quizzes.Add(quiz);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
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
        var quiz = await context.Quizzes.Include(item => item.QuizCategories)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return quiz ?? Option<Quiz>.None;
    }

    public async Task<bool> TrySaveUpdateAsync(CancellationToken cancellationToken)
    {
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

    public Task<bool> IsThereAQuizAnIdAsync(QuizId id, CancellationToken cancellationToken)
        => context.Quizzes.AnyAsync(quiz => quiz.Id == id, cancellationToken);

    public async Task<bool> SaveQuizImageAsync(QuizImage quizImage, CancellationToken cancellationToken)
    {
        context.QuizImages.Add(quizImage);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(QuizId id, CancellationToken cancellationToken)
    {
        var deletedRows = await context.Quizzes
            .Where(quiz => quiz.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deletedRows > 0;
    }

    private static bool IsTitleConflict(DbUpdateException exception)
        => exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_quizzes_title"
        };
}
