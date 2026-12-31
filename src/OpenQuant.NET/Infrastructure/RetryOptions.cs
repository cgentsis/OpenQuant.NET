namespace OpenQuant.Infrastructure;

/// <summary>
/// Configures the retry-with-backoff behaviour of <see cref="Retry"/>.
/// All properties are <c>init</c>-only so the policy is immutable after construction.
/// </summary>
public sealed record RetryOptions
{
    private int _maxRetries = 3;
    private TimeSpan _baseDelay = TimeSpan.FromMilliseconds(250);
    private double _backoffMultiplier = 2.0;
    private TimeSpan? _maxDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the maximum number of retry attempts after the initial call.
    /// Defaults to <c>3</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>value</c> is negative.</exception>
    public int MaxRetries
    {
        get => _maxRetries;
        init => _maxRetries = value < 0 ? throw new ArgumentOutOfRangeException(nameof(MaxRetries), value, "MaxRetries must be non-negative.") : value;
    }

    /// <summary>
    /// Gets the base delay used for exponential back-off.
    /// Defaults to 250 milliseconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>value</c> is negative.</exception>
    public TimeSpan BaseDelay
    {
        get => _baseDelay;
        init => _baseDelay = value < TimeSpan.Zero ? throw new ArgumentOutOfRangeException(nameof(BaseDelay), value, "BaseDelay must be non-negative.") : value;
    }

    /// <summary>
    /// Gets the back-off multiplier applied to <see cref="BaseDelay"/> on each
    /// successive retry. Defaults to <c>2.0</c> (exponential back-off).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>value</c> is zero, negative, NaN, or infinite.</exception>
    public double BackoffMultiplier
    {
        get => _backoffMultiplier;
        init => _backoffMultiplier = value <= 0 || double.IsNaN(value) || double.IsInfinity(value) ? throw new ArgumentOutOfRangeException(nameof(BackoffMultiplier), value, "BackoffMultiplier must be a positive finite number.") : value;
    }

    /// <summary>
    /// Gets the maximum delay for any single back-off interval.
    /// <c>null</c> means the delay is uncapped.
    /// Defaults to 10 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>value</c> is negative.</exception>
    public TimeSpan? MaxDelay
    {
        get => _maxDelay;
        init => _maxDelay = value.HasValue && value.Value < TimeSpan.Zero ? throw new ArgumentOutOfRangeException(nameof(MaxDelay), value, "MaxDelay must be non-negative.") : value;
    }
}
