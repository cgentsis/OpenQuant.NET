using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenQuant.Infrastructure;

/// <summary>
/// Provides retry-with-exponential-back-off for transient failures.
/// </summary>
/// <remarks>
/// <para>
/// The <see cref="RunAsync{T}"/> method is pure orchestration — it has no logging
/// dependency and does not swallow exceptions.
/// </para>
/// <para>
/// <b>Important:</b> the supplied <c>action</c> must be safe to invoke more than
/// once (idempotent). Retrying a non-idempotent operation may produce duplicate
/// side-effects.
/// </para>
/// </remarks>
internal static class Retry
{
    /// <summary>
    /// Gets or sets the function used to wait between retry attempts. Defaults to
    /// <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// Internal test seam: unit tests replace this with a recording function to
    /// assert the exact computed delays without real waiting. Restore the default
    /// after use.
    /// </remarks>
    internal static Func<TimeSpan, CancellationToken, Task> DelayFunc { get; set; } =
        static (delay, cancellationToken) => Task.Delay(delay, cancellationToken);

    /// <summary>
    /// Runs <paramref name="action"/> with retry-on-transient-failure using
    /// exponential back-off.
    /// </summary>
    /// <param name="action">
    /// The async operation to execute. Must be safe to repeat (idempotent).
    /// Receives the current <see cref="CancellationToken"/>.
    /// </param>
    /// <param name="isTransient">
    /// Predicate that returns <c>true</c> when an exception is considered
    /// transient and should trigger a retry.
    /// </param>
    /// <param name="options">
    /// Retry policy configuration (max retries, base delay, back-off multiplier,
    /// and optional max delay cap).
    /// </param>
    /// <param name="retryAfterProvider">
    /// Optional callback that, given the current exception, returns a
    /// <see cref="TimeSpan"/> to wait before the next retry. When it returns
    /// <c>null</c> (the default), the computed exponential back-off is used
    /// instead. Call sites may use this to honour a <c>Retry-After</c> header.
    /// </param>
    /// <param name="cancellationToken">
    /// Token used to cancel pending delay waits. If cancellation is requested
    /// while waiting, an <see cref="OperationCanceledException"/> is thrown
    /// (the original failure is not swallowed).
    /// </param>
    /// <typeparam name="T">The type of result returned by <paramref name="action"/>.</typeparam>
    /// <returns>The result produced by <paramref name="action"/>.</returns>
    /// <exception cref="OperationCanceledException">
    /// Thrown when <paramref name="cancellationToken"/> is cancelled while
    /// waiting for a back-off delay.
    /// </exception>
    /// <exception cref="T">
    /// The last exception thrown by <paramref name="action"/> when all retries
    /// are exhausted or the failure is non-transient.
    /// </exception>
    public static async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> action,
        Func<Exception, bool> isTransient,
        RetryOptions options,
        Func<Exception, TimeSpan?>? retryAfterProvider = null,
        CancellationToken cancellationToken = default)
    {
        var attempt = 0;

        while (true)
        {
            try
            {
                return await action(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw; // OperationCanceledException propagates as-is.
            }
            catch (Exception ex)
            {
                if (attempt >= options.MaxRetries || !isTransient(ex))
                {
                    throw;
                }

                var delay = ComputeDelay(attempt, options, retryAfterProvider, ex);

                if (delay.HasValue)
                {
                    await DelayFunc(delay.Value, cancellationToken).ConfigureAwait(false);
                }

                attempt++;
            }
        }
    }

    private static TimeSpan? ComputeDelay(
        int attempt,
        RetryOptions options,
        Func<Exception, TimeSpan?>? retryAfterProvider,
        Exception exception)
    {
        if (retryAfterProvider is { } provider)
        {
            var provided = provider(exception);
            if (provided.HasValue)
            {
                return provided;
            }
        }

        double delayMs = options.BaseDelay.TotalMilliseconds * Math.Pow(options.BackoffMultiplier, attempt);

        if (options.MaxDelay.HasValue &&
            (double.IsNaN(delayMs) || double.IsInfinity(delayMs) || delayMs > options.MaxDelay.Value.TotalMilliseconds))
        {
            return options.MaxDelay.Value;
        }

        // Task.Delay rejects delays above ~49.7 days (uint.MaxValue - 1 ms); clamp before TimeSpan conversion
        // so uncapped overflow can never produce a delay that Task.Delay rejects.
        if (double.IsNaN(delayMs) || double.IsInfinity(delayMs) || delayMs > (double)int.MaxValue - 1)
        {
            return TimeSpan.FromMilliseconds(int.MaxValue - 1L);
        }

        return TimeSpan.FromMilliseconds(Math.Max(0, delayMs));
    }
}
