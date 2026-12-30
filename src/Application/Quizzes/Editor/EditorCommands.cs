using Domain.Quizzes.Editor;
using MediatR;

namespace Application.Quizzes.Editor;

public sealed record DraftResult(Guid Id, long Revision, Guid? PublishedId, QuizDocument Document);
public sealed record PublishedResult(Guid VersionId, int Variant, long Revision, string Visibility, bool AllowCopy);
public sealed record SaveDraft(Guid? Id, long Revision, QuizDocument Document) : IRequest<DraftResult>;
public sealed record PublishDraft(Guid Id, long Revision, string Visibility, bool AllowCopy, bool ConfirmPublic)
    : IRequest<PublishedResult>;
public sealed record DuplicateQuiz(Guid Id, Guid VersionId, Guid[] QuestionIds) : IRequest<DraftResult>;
public sealed record SetBookmark(Guid Id, bool Saved) : IRequest;

public interface IQuizEditor
{
    Task<DraftResult> SaveAsync(SaveDraft command, CancellationToken token);
    Task<PublishedResult> PublishAsync(PublishDraft command, CancellationToken token);
    Task<DraftResult> DuplicateAsync(DuplicateQuiz command, CancellationToken token);
    Task BookmarkAsync(SetBookmark command, CancellationToken token);
}

public sealed class EditorCommands(IQuizEditor editor) : IRequestHandler<SaveDraft, DraftResult>,
    IRequestHandler<PublishDraft, PublishedResult>, IRequestHandler<DuplicateQuiz, DraftResult>, IRequestHandler<SetBookmark>
{
    public Task Handle(SetBookmark request, CancellationToken token) => editor.BookmarkAsync(request, token);
    public Task<DraftResult> Handle(SaveDraft request, CancellationToken token) => editor.SaveAsync(request, token);
    public Task<PublishedResult> Handle(PublishDraft request, CancellationToken token) => editor.PublishAsync(request, token);
    public Task<DraftResult> Handle(DuplicateQuiz request, CancellationToken token) => editor.DuplicateAsync(request, token);
}

public sealed class EditorException(int status, string message, Dictionary<string, string[]>? errors = null)
    : Exception(message)
{
    public int Status { get; } = status;
    public Dictionary<string, string[]>? Errors { get; } = errors;
    public static EditorException Invalid(string message) => new(400, message);
    public static EditorException Missing() => new(404, "Quiz or file unavailable.");
    public static EditorException Conflict(string message) => new(409, message);
}
