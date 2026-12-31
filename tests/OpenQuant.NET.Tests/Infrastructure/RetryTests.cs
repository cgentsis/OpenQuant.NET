using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenQuant.Infrastructure;

namespace OpenQuant.Tests.Infrastructure;

[Collection("RetryDelaySeam")]
public sealed class RetryTests
{
    [Fact]
    public async Task SucceedsOnFirstAttempt_InvokedExactlyOnce()
    {
        var attemptCount = 0;
        var options = new RetryOptions { MaxRetries = 3 };

        var result = await Retry.RunAsync<int>(
            _ =>
            {
                attemptCount++;
                return Task.FromResult(42);
            },
            _ => true,
            options);

        Assert.Equal(42, result);
        Assert.Equal(1, attemptCount);
    }

    [Fact]
    public async Task TransientFailureThenSuccess_RetriedAndResultReturned()
    {
        var attemptCount = 0;
        var options = new RetryOptions { MaxRetries = 3 };

        var result = await Retry.RunAsync<string>(
            async _ =>
            {
                attemptCount++;
                if (attemptCount < 2)
                {
                    throw new InvalidOperationException("transient");
                }

                return "ok";
            },
            ex => ex is InvalidOperationException,
            options);

        Assert.Equal("ok", result);
        Assert.Equal(2, attemptCount);
    }

    [Fact]
    public async Task AllAttemptsTransient_LastExceptionPropagates()
    {
        var attemptCount = 0;
        var options = new RetryOptions { MaxRetries = 2 };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Retry.RunAsync<int>(
                _ =>
                {
                    attemptCount++;
                    throw new InvalidOperationException("always transient");
                },
                ex => ex is InvalidOperationException,
                options));

        Assert.Equal("always transient", ex.Message);
        Assert.Equal(3, attemptCount); // initial + 2 retries
    }

    [Fact]
    public async Task NonTransientFailure_PropagatesImmediately()
    {
        var attemptCount = 0;
        var options = new RetryOptions { MaxRetries = 3 };

        var ex = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await Retry.RunAsync<int>(
                _ =>
                {
                    attemptCount++;
                    throw new ArgumentException("not transient");
                },
                ex => ex is InvalidOperationException,
                options));

        Assert.Equal("not transient", ex.Message);
        Assert.Equal(1, attemptCount);
    }

    [Fact]
    public async Task BackoffSequence_CorrectExponentialDelays()
    {
        var attemptCount = 0;
        var delays = CaptureDelays();

        var options = new RetryOptions
        {
            MaxRetries = 3,
            BaseDelay = TimeSpan.FromMilliseconds(10),
            BackoffMultiplier = 2.0,
            MaxDelay = TimeSpan.FromSeconds(10),
        };

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await Retry.RunAsync<int>(
                    _ =>
                    {
                        attemptCount++;
                        throw new InvalidOperationException("transient");
                    },
                    ex => ex is InvalidOperationException,
                    options,
                    retryAfterProvider: _ => null,
                    cancellationToken: default));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(4, attemptCount); // initial + 3 retries
        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(10),
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(40),
            },
            delays);
    }

    [Fact]
    public async Task MaxDelay_CapsComputedDelay()
    {
        var attemptCount = 0;
        var delays = CaptureDelays();

        var options = new RetryOptions
        {
            MaxRetries = 4,
            BaseDelay = TimeSpan.FromMilliseconds(10),
            BackoffMultiplier = 2.0,
            MaxDelay = TimeSpan.FromMilliseconds(25),
        };

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await Retry.RunAsync<int>(
                    _ =>
                    {
                        attemptCount++;
                        throw new InvalidOperationException("transient");
                    },
                    ex => ex is InvalidOperationException,
                    options,
                    cancellationToken: default));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(5, attemptCount); // initial + 4 retries
        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(10),
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(25),
                TimeSpan.FromMilliseconds(25),
            },
            delays);
    }

    [Fact]
    public async Task RetryAfterProvider_OverridesComputedBackoff()
    {
        var attemptCount = 0;
        var delays = CaptureDelays();

        var options = new RetryOptions
        {
            MaxRetries = 2,
            BaseDelay = TimeSpan.FromMilliseconds(100),
            BackoffMultiplier = 2.0,
        };

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await Retry.RunAsync<int>(
                    _ =>
                    {
                        attemptCount++;
                        throw new InvalidOperationException("transient");
                    },
                    ex => ex is InvalidOperationException,
                    options,
                    retryAfterProvider: _ => TimeSpan.FromMilliseconds(5),
                    cancellationToken: default));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(3, attemptCount); // initial + 2 retries
        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(5),
                TimeSpan.FromMilliseconds(5),
            },
            delays);
    }

    [Fact]
    public async Task RetryAfterProvider_ReturnsNull_FallsBackToComputedBackoff()
    {
        var attemptCount = 0;
        var delays = CaptureDelays();

        var options = new RetryOptions
        {
            MaxRetries = 2,
            BaseDelay = TimeSpan.FromMilliseconds(10),
            BackoffMultiplier = 2.0,
        };

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await Retry.RunAsync<int>(
                    _ =>
                    {
                        attemptCount++;
                        throw new InvalidOperationException("transient");
                    },
                    ex => ex is InvalidOperationException,
                    options,
                    retryAfterProvider: _ => null,
                    cancellationToken: default));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(3, attemptCount); // initial + 2 retries
        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(10),
                TimeSpan.FromMilliseconds(20),
            },
            delays);
    }

    [Fact]
    public async Task CancellationDuringDelay_ThrowsOperationCanceledException()
    {
        var attemptCount = 0;
        using var cts = new CancellationTokenSource();
        var options = new RetryOptions
        {
            MaxRetries = 3,
            BaseDelay = TimeSpan.FromMilliseconds(500), // long enough to cancel
            BackoffMultiplier = 2.0,
        };

        var task = Retry.RunAsync<int>(
            _ =>
            {
                attemptCount++;
                throw new InvalidOperationException("transient");
            },
            ex => ex is InvalidOperationException,
            options,
            cancellationToken: cts.Token);

        // Cancel after a short delay
        await Task.Delay(50);
        await cts.CancelAsync();

        var ex = await Assert.ThrowsAsync<TaskCanceledException>(async () =>
            await task);

        // TaskCanceledException is thrown by Task.Delay when the token is cancelled;
        // it is a subclass of OperationCanceledException, satisfying the spec.
        Assert.NotNull(ex.Message);

        // At least one attempt must have happened
        Assert.True(attemptCount >= 1);
    }

    [Fact]
    public async Task MaxRetriesZero_SingleAttemptNoRetry()
    {
        var attemptCount = 0;
        var options = new RetryOptions { MaxRetries = 0 };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Retry.RunAsync<int>(
                _ =>
                {
                    attemptCount++;
                    throw new InvalidOperationException("no retry");
                },
                ex => ex is InvalidOperationException,
                options));

        Assert.Equal("no retry", ex.Message);
        Assert.Equal(1, attemptCount);
    }

    // RetryOptions validation tests
    [Fact]
    public void RetryOptions_DefaultMaxRetries_IsThree()
    {
        var options = new RetryOptions();
        Assert.Equal(3, options.MaxRetries);
    }

    [Fact]
    public void RetryOptions_DefaultBaseDelay_Is250Ms()
    {
        var options = new RetryOptions();
        Assert.Equal(TimeSpan.FromMilliseconds(250), options.BaseDelay);
    }

    [Fact]
    public void RetryOptions_DefaultBackoffMultiplier_Is2()
    {
        var options = new RetryOptions();
        Assert.Equal(2.0, options.BackoffMultiplier);
    }

    [Fact]
    public void RetryOptions_DefaultMaxDelay_Is10Seconds()
    {
        var options = new RetryOptions();
        Assert.Equal(TimeSpan.FromSeconds(10), options.MaxDelay);
    }

    [Fact]
    public void RetryOptions_InitMaxRetries_AcceptZero()
    {
        var options = new RetryOptions { MaxRetries = 0 };
        Assert.Equal(0, options.MaxRetries);
    }

    [Fact]
    public void RetryOptions_InitMaxRetries_RejectsNegative()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { MaxRetries = -1 });
        Assert.Contains("MaxRetries", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitBaseDelay_AcceptZero()
    {
        var options = new RetryOptions { BaseDelay = TimeSpan.Zero };
        Assert.Equal(TimeSpan.Zero, options.BaseDelay);
    }

    [Fact]
    public void RetryOptions_InitBaseDelay_RejectsNegative()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { BaseDelay = TimeSpan.FromMilliseconds(-1) });
        Assert.Contains("BaseDelay", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitBackoffMultiplier_AcceptOne()
    {
        var options = new RetryOptions { BackoffMultiplier = 1.0 };
        Assert.Equal(1.0, options.BackoffMultiplier);
    }

    [Fact]
    public void RetryOptions_InitBackoffMultiplier_RejectsZero()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { BackoffMultiplier = 0 });
        Assert.Contains("BackoffMultiplier", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitBackoffMultiplier_RejectsNegative()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { BackoffMultiplier = -1 });
        Assert.Contains("BackoffMultiplier", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitBackoffMultiplier_RejectsNaN()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { BackoffMultiplier = double.NaN });
        Assert.Contains("BackoffMultiplier", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitBackoffMultiplier_RejectsPositiveInfinity()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { BackoffMultiplier = double.PositiveInfinity });
        Assert.Contains("BackoffMultiplier", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_InitMaxDelay_AcceptNull()
    {
        var options = new RetryOptions { MaxDelay = null };
        Assert.Null(options.MaxDelay);
    }

    [Fact]
    public void RetryOptions_InitMaxDelay_AcceptZero()
    {
        var options = new RetryOptions { MaxDelay = TimeSpan.Zero };
        Assert.Equal(TimeSpan.Zero, options.MaxDelay);
    }

    [Fact]
    public void RetryOptions_InitMaxDelay_RejectsNegative()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new RetryOptions { MaxDelay = TimeSpan.FromMilliseconds(-1) });
        Assert.Contains("MaxDelay", ex.ParamName);
    }

    [Fact]
    public void RetryOptions_Immutability_InitOnlyProperties()
    {
        var options = new RetryOptions { MaxRetries = 5, BaseDelay = TimeSpan.FromSeconds(1) };
        Assert.Equal(5, options.MaxRetries);

        var clone = options with { MaxRetries = 10 };
        Assert.Equal(10, clone.MaxRetries);
        Assert.Equal(5, options.MaxRetries); // original unchanged
    }

    [Fact]
    public async Task ComputeDelay_Overflow_CapsToMaxDelay()
    {
        var delays = CaptureDelays();
        var attemptCount = 0;
        var options = new RetryOptions
        {
            MaxRetries = 4,
            BaseDelay = TimeSpan.FromDays(10),
            BackoffMultiplier = 1e10,
            MaxDelay = TimeSpan.FromSeconds(10),
        };

        int result;
        try
        {
            result = await Retry.RunAsync<int>(
                _ =>
                {
                    attemptCount++;
                    if (attemptCount < 3)
                    {
                        throw new InvalidOperationException("transient");
                    }

                    return Task.FromResult(42);
                },
                ex => ex is InvalidOperationException,
                options,
                cancellationToken: default);
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(42, result);
        Assert.Equal(new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10) }, delays);
    }

    [Fact]
    public async Task ComputeDelay_UncappedOverflow_ReturnsFiniteTaskDelaySafeValue()
    {
        var delays = CaptureDelays();
        var options = new RetryOptions
        {
            MaxRetries = 2,
            BaseDelay = TimeSpan.FromDays(100),
            BackoffMultiplier = 1e12,
            MaxDelay = null,
        };

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Retry.RunAsync<int>(
                    _ => Task.FromException<int>(new InvalidOperationException("transient")),
                    ex => ex is InvalidOperationException,
                    options,
                    cancellationToken: default));
        }
        finally
        {
            Retry.DelayFunc = (delay, ct) => Task.Delay(delay, ct);
        }

        Assert.Equal(2, delays.Count);
        Assert.All(delays, d =>
        {
            Assert.True(d > TimeSpan.Zero);
            Assert.True(d <= TimeSpan.FromMilliseconds(int.MaxValue - 1L), $"Delay {d} must be accepted by Task.Delay.");
        });
    }

    private static List<TimeSpan> CaptureDelays()
    {
        var delays = new List<TimeSpan>();
        Retry.DelayFunc = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
        return delays;
    }
}
