using Domain.Quizzes;

namespace Application.Common.Interfaces.Queries;

public interface IQuizQueries
{
    Task<IReadOnlyList<Quiz>> GetAllAsync(CancellationToken cancellationToken);
}
