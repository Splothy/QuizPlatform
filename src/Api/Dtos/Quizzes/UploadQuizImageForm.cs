namespace Api.Dtos.Quizzes;

public sealed record UploadQuizImageForm
{
    public IFormFile? File { get; set; }
}
