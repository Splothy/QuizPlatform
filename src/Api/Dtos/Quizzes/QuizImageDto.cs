using Domain.Quizzes;

namespace Api.Dtos.Quizzes;

public sealed record QuizImageDto(Guid Id, Guid QuizId, string OriginalName)
{
    public static QuizImageDto FromDomainModel(QuizImage image)
        => new(image.Id.Value, image.QuizId.Value, image.OriginalName);
}
