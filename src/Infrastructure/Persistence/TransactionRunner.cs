using System.Data;
using Application.Common.Interfaces.Services;
using LanguageExt;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence;

public sealed class TransactionRunner(ApplicationDbContext context) : ITransactionRunner
{
    public async Task<Either<TError, TResult>> ExecuteAsync<TError, TResult>(
        Func<CancellationToken, Task<Either<TError, TResult>>> operation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        var result = await operation(cancellationToken);

        if (result.IsRight)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        return result;
    }
}
