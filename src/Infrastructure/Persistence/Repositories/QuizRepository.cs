using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Domain.Quizzes;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizRepository(ApplicationDbContext context) : IQuizRepository, IQuizQueries
{
    public async Task<IReadOnlyList<Quiz>> GetAllAsync(CancellationToken cancellationToken)
        => await context.Quizzes.AsNoTracking()
            .Include(quiz => quiz.QuizCategories)
            .ThenInclude(link => link.Category)
            .OrderBy(quiz => quiz.Title)
            .ToListAsync(cancellationToken);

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
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_quizzes_title"
        })
        {
            context.Quizzes.Remove(quiz);
            return false;
        }
    }
}
