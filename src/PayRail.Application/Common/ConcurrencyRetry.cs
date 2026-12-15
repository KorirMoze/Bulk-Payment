using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Persistence;

namespace PayRail.Application.Common;

/// <summary>
/// Repeats a whole unit of work on <see cref="ConcurrencyConflictException"/> (§4.1): clears tracked state,
/// waits a short jittered delay, and retries. After the last attempt the exception propagates so the broker
/// (or the calling worker) redelivers.
/// </summary>
public static class ConcurrencyRetry
{
    public const int DefaultMaxAttempts = 3;

    public static async Task<T> ExecuteAsync<T>(
        IUnitOfWork unitOfWork,
        ILogger logger,
        string operation,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken,
        int maxAttempts = DefaultMaxAttempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action(cancellationToken);
            }
            catch (ConcurrencyConflictException ex) when (attempt < maxAttempts)
            {
                unitOfWork.ClearChanges();
                logger.LogWarning(ex, "Concurrency conflict in {Operation}; retrying (attempt {Attempt}/{MaxAttempts})", operation, attempt, maxAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(10, 50) * attempt), cancellationToken);
            }
        }
    }

    public static Task ExecuteAsync(
        IUnitOfWork unitOfWork,
        ILogger logger,
        string operation,
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken,
        int maxAttempts = DefaultMaxAttempts) =>
        ExecuteAsync(
            unitOfWork,
            logger,
            operation,
            async ct =>
            {
                await action(ct);
                return true;
            },
            cancellationToken,
            maxAttempts);
}
