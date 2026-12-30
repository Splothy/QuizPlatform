namespace Application.Quizzes.Editor;

public interface IMediaStore
{
    Task PutAsync(string key, byte[] bytes, CancellationToken token);
    Task<byte[]> ReadAsync(string key, CancellationToken token);
    Task DeleteAsync(string key, CancellationToken token);
}
