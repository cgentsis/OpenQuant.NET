namespace OpenQuant.Infrastructure;

/// <summary>
/// Configures the retry-with-backoff behaviour of <see cref="Retry"/>.
/// All properties are <c>init</c>-only so the policy is immutable after construction.
/// </summary>
public sealed record RetryOptions
{
    /// <summary>
    /// Gets the maximum number of retry attempts after the initial call.
    /// Defaults to <c>3</c>.
    /// </summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>
    /// Gets the base delay used for exponential back-off.
    /// Defaults to 250 milliseconds.
    /// </summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets the back-off multiplier applied to <see cref="BaseDelay"/> on each
    /// successive retry. Defaults to <c>2.0</c> (exponential back-off).
    /// </summary>
    public double BackoffMultiplier { get; init; } = 2.0;

    /// <summary>
    /// Gets the maximum delay for any single back-off interval.
    /// <c>null</c> means the delay is uncapped.
    /// Defaults to 10 seconds.
    /// </summary>
    public TimeSpan? MaxDelay { get; init; } = TimeSpan.FromSeconds(10);
}
