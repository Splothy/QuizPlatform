using LanguageExt;

namespace Application.Common.Interfaces.Services;

public interface  ITransactionRunner
{
    Task<Either<TError, TResult>> ExecuteAsync<TError, TResult>(
        Func<CancellationToken, Task<Either<TError, TResult>>> operation,
        CancellationToken cancellationToken);
}
