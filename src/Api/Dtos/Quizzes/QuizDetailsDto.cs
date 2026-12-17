using Api.Dtos.Categories;
using Domain.Quizzes;

namespace Api.Dtos.Quizzes;

public sealed record QuizDetailsDto(
    Guid Id,
    string Title,
    string Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<CategoryDto> Categories,
    QuizSettingsDto Settings,
    IReadOnlyList<QuestionDto> Questions)
{
    public static QuizDetailsDto FromDomainModel(Quiz quiz) => new(
        quiz.Id.Value,
        quiz.Title,
        quiz.Description,
        quiz.CreatedAt,
        quiz.UpdatedAt,
        quiz.QuizCategories.Select(link => CategoryDto.FromDomainModel(link.Category!)).ToArray(),
        QuizSettingsDto.FromDomainModel(quiz.Settings),
        quiz.Questions.OrderBy(question => question.Position).Select(QuestionDto.FromDomainModel).ToArray());
}

public sealed record QuestionDto(Guid Id, string Text, IReadOnlyList<AnswerDto> Answers)
{
    public static QuestionDto FromDomainModel(Question question) => new(
        question.Id.Value,
        question.Text,
        question.Answers.OrderBy(answer => answer.Position).Select(AnswerDto.FromDomainModel).ToArray());
}

public sealed record AnswerDto(Guid Id, string Text, bool IsCorrect)
{
    public static AnswerDto FromDomainModel(Answer answer)
        => new(answer.Id.Value, answer.Text, answer.IsCorrect);
}
