using System.Net;
using System.Net.Http.Headers;
using System.Text;
using OpenQuant.Providers.YahooFinance;

namespace OpenQuant.Tests.Providers.YahooFinance;

public class YahooFinanceProviderTests
{
    // -----------------------------------------------------------------------
    // Constants
    private const string ValidChartJson = """
        {
          "chart": {
            "result": [{
              "timestamp": [1704067200, 1704153600],
              "indicators": {
                "quote": [{
                  "open":   [100.0, 102.0],
                  "high":   [105.0, 107.0],
                  "low":    [99.0,  101.0],
                  "close":  [104.0, 106.0],
                  "volume": [1000,  2000]
                }]
              }
            }],
            "error": null
          }
        }
        """;

    private const string EmptyResultJson = """
        {
          "chart": {
            "result": [{
              "timestamp": null,
              "indicators": { "quote": [{}] }
            }],
            "error": null
          }
        }
        """;

    private const string ErrorJson = """
        {
          "chart": {
            "result": null,
            "error": { "code": "Not Found", "description": "No data found" }
          }
        }
        """;

    private const string FiveCandlesJson = """
        {
          "chart": {
            "result": [{
              "timestamp": [1704067200, 1704153600, 1704240000, 1704326400, 1704412800],
              "indicators": {
                "quote": [{
                  "open":   [100.0, 101.0, 102.0, 103.0, 104.0],
                  "high":   [105.0, 106.0, 107.0, 108.0, 109.0],
                  "low":    [99.0,  100.0, 101.0, 102.0, 103.0],
                  "close":  [101.0, 102.0, 103.0, 104.0, 105.0],
                  "volume": [1000,  1100,  1200,  1300,  1400]
                }]
              }
            }],
            "error": null
          }
        }
        """;

    // -----------------------------------------------------------------------
    // Public test methods
    [Fact]
    public async Task GetHistoricalCandlesAsync_ParsesValidResponse()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(106.0m, candles[1].Close);
        Assert.Equal(1000L, candles[0].Volume);
        Assert.Equal(2000L, candles[1].Volume);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_ReturnsEmptyForNoData()
    {
        using var client = CreateMockClient(EmptyResultJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "INVALID",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Empty(candles);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_ThrowsOnErrorResponse()
    {
        using var client = CreateMockClient(ErrorJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.GetHistoricalCandlesAsync("BAD", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task GetLatestCandleAsync_ReturnsLastCandle()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candle = await provider.GetLatestCandleAsync("AAPL");

        Assert.NotNull(candle);
        Assert.Equal(106.0m, candle.Close);
    }

    [Fact]
    public void Name_ReturnsYahooFinance()
    {
        using var client = new HttpClient();
        var provider = new YahooFinanceProvider(client);

        Assert.Equal("Yahoo Finance", provider.Name);
    }

    [Fact]
    public async Task GetCandlesAsync_WhenCountEqualsAvailable_ReturnsAllCandles()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 2);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(106.0m, candles[1].Close);
    }

    [Fact]
    public async Task GetCandlesAsync_ReturnsAvailableCandlesWhenFewerThanRequested()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 10);

        Assert.Equal(2, candles.Count);
    }

    [Fact]
    public async Task GetCandlesAsync_ThrowsOnEmptySymbol()
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.GetCandlesAsync(string.Empty, DateTimeOffset.UtcNow, 5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetCandlesAsync_ThrowsOnCountLessThanOne(int count)
    {
        using var client = CreateMockClient(ValidChartJson);
        var provider = new YahooFinanceProvider(client);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, count));
    }

    [Fact]
    public async Task GetCandlesAsync_WithFiveCandles_ReturnsLastTwo()
    {
        using var client = CreateMockClient(FiveCandlesJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 2);

        Assert.Equal(2, candles.Count);
        Assert.Equal(104.0m, candles[0].Close);
        Assert.Equal(105.0m, candles[1].Close);
        Assert.Equal(1300L, candles[0].Volume);
        Assert.Equal(1400L, candles[1].Volume);
    }

    [Fact]
    public async Task GetCandlesAsync_WithFiveCandles_ReturnsLastOne()
    {
        using var client = CreateMockClient(FiveCandlesJson);
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 1);

        Assert.Single(candles);
        Assert.Equal(105.0m, candles[0].Close);
        Assert.Equal(104.0m, candles[0].Open);
        Assert.Equal(1400L, candles[0].Volume);
    }

    [Fact]
    public async Task GetLatestCandleAsync_EmptyResult_ReturnsNull()
    {
        using var client = CreateMockClient(EmptyResultJson);
        var provider = new YahooFinanceProvider(client);

        var candle = await provider.GetLatestCandleAsync("EMPTY");

        Assert.Null(candle);
    }

    [Fact]
    public async Task GetCandlesAsync_429Then200_SucceedsAfterRetries()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetCandlesAsync("AAPL", DateTimeOffset.UtcNow, 2);

        Assert.Equal(2, candles.Count);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public void GetRetryDelay_DeltaSeconds_ReturnsExactValue()
    {
        var retryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42));
        var delay = YahooFinanceProvider.GetRetryDelay(retryAfter, attempt: 2);
        Assert.Equal(TimeSpan.FromSeconds(42), delay);
    }

    [Fact]
    public void GetRetryDelay_DeltaSecondsHeaderFromResponse_ReturnsExactValue()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42));

        // response.Headers.RetryAfter returns the typed RetryConditionHeaderValue
        // whose Delta property should match what we set.
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.NotNull(response.Headers.RetryAfter.Delta);
        Assert.Equal(TimeSpan.FromSeconds(42), response.Headers.RetryAfter.Delta);

        var delay = YahooFinanceProvider.GetRetryDelay(response.Headers.RetryAfter, attempt: 0);
        Assert.Equal(TimeSpan.FromSeconds(42), delay);
    }

    [Fact]
    public void GetRetryDelay_HttpDate_ReturnsCorrectDelay()
    {
        var futureDate = DateTimeOffset.UtcNow.AddSeconds(30);
        var retryAfter = new RetryConditionHeaderValue(futureDate);
        var delay = YahooFinanceProvider.GetRetryDelay(retryAfter, attempt: 0);
        Assert.True(
            delay >= TimeSpan.FromSeconds(29) && delay <= TimeSpan.FromSeconds(31),
            $"Expected ~30s delay but got {delay.TotalSeconds}s");
    }

    [Fact]
    public void GetRetryDelay_HttpDateInPast_ReturnsZero()
    {
        var pastDate = DateTimeOffset.UtcNow.AddSeconds(-10);
        var retryAfter = new RetryConditionHeaderValue(pastDate);
        var delay = YahooFinanceProvider.GetRetryDelay(retryAfter, attempt: 0);
        Assert.Equal(TimeSpan.Zero, delay);
    }

    [Fact]
    public void GetRetryDelay_NullRetryAfterFallsBackToExponentialBackoff()
    {
        // When Retry-After is null, we fall through to exponential backoff with full jitter.
        var delay = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 0);
        Assert.True(
            delay >= TimeSpan.Zero && delay <= TimeSpan.FromSeconds(1),
            $"Expected [0s, 1s] with full jitter but got {delay.TotalSeconds}s");
    }

    [Fact]
    public void GetRetryDelay_RawNegativeRetryAfterHeaderYieldsNullRetryCondition()
    {
        // A raw "Retry-After: -1" header cannot be parsed; TryAddWithoutValidation
        // stores it but the typed RetryAfter property returns null.
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.TryAddWithoutValidation("Retry-After", "-1");

        // The typed RetryAfter should be null because "-1" is not a valid HTTP-date or delta-seconds.
        Assert.Null(response.Headers.RetryAfter);

        var delay = YahooFinanceProvider.GetRetryDelay(response.Headers.RetryAfter, attempt: 0);

        // Falls back to exponential backoff with jitter (attempt 0 → [250ms, 1s]).
        Assert.True(
            delay >= TimeSpan.FromMilliseconds(250) && delay <= TimeSpan.FromSeconds(1),
            $"Expected [250ms, 1s] but got {delay.TotalSeconds}s");
    }

    [Fact]
    public void GetRetryDelay_HugeDeltaSecondsClampsTo60Seconds()
    {
        var retryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(int.MaxValue));
        var delay = YahooFinanceProvider.GetRetryDelay(retryAfter, attempt: 0);
        Assert.True(
            delay <= TimeSpan.FromSeconds(60),
            $"Expected <= 60s clamp but got {delay.TotalSeconds}s");
    }

    [Fact]
    public void GetRetryDelay_NullHeaderUsesExponentialFallback()
    {
        // With the 250 ms floor, delay is in [250ms, cappedExponentialBackoff].
        var delay0 = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 0);
        var delay1 = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 1);
        var delay2 = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 2);

        Assert.True(
            delay0 >= TimeSpan.FromMilliseconds(250) && delay0 <= TimeSpan.FromSeconds(1),
            $"Attempt 0: expected [250ms, 1s] with jitter but got {delay0.TotalSeconds}s");
        Assert.True(
            delay1 >= TimeSpan.FromMilliseconds(250) && delay1 <= TimeSpan.FromSeconds(2),
            $"Attempt 1: expected [250ms, 2s] with jitter but got {delay1.TotalSeconds}s");
        Assert.True(
            delay2 >= TimeSpan.FromMilliseconds(250) && delay2 <= TimeSpan.FromSeconds(4),
            $"Attempt 2: expected [250ms, 4s] with jitter but got {delay2.TotalSeconds}s");
    }

    [Fact]
    public void GetRetryDelay_ExponentialFallbackCappedAt60Seconds()
    {
        // attempt 5 -> 2^5 = 32s, attempt 6 -> 2^6 = 64s (should clamp)
        var delay5 = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 5);
        var delay6 = YahooFinanceProvider.GetRetryDelay(retryAfter: null, attempt: 6);

        Assert.True(
            delay5 >= TimeSpan.FromMilliseconds(250) && delay5 <= TimeSpan.FromSeconds(60),
            $"Attempt 5: expected [250ms, 60s] but got {delay5.TotalSeconds}s");
        Assert.True(
            delay6 >= TimeSpan.FromMilliseconds(250) && delay6 <= TimeSpan.FromSeconds(60),
            $"Attempt 6: expected [250ms, 60s] but got {delay6.TotalSeconds}s");
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_429Then200_SucceedsAfterRetries()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(3, handler.RequestCount);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_FiveConsecutive429s_ThrowsHttpRequestException()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
            QueuedResponse.TooManyRequests(retryAfterSeconds: 0),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.GetHistoricalCandlesAsync("AAPL", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));

        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Equal(5, handler.RequestCount);
        Assert.Contains("transient", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_503Then200_SucceedsAfterRetry()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.ServiceUnavailable(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_400BadRequest_ThrowsImmediately()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.BadRequest(),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.GetHistoricalCandlesAsync("AAPL", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));

        Assert.Equal(1, handler.RequestCount);
        Assert.Contains("400", ex.Message);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_PreCancelledToken_ThrowsOperationCanceledException()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var ex = await Record.ExceptionAsync(() =>
            provider.GetHistoricalCandlesAsync(
                "AAPL",
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UtcNow,
                cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ex);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_408RequestTimeoutThen200_SucceedsAfterRetry()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.RequestTimeout(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_502BadGatewayThen200_SucceedsAfterRetry()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.BadGateway(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_504GatewayTimeoutThen200_SucceedsAfterRetry()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.GatewayTimeout(retryAfterSeconds: 0),
            QueuedResponse.Ok(ValidChartJson),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var candles = await provider.GetHistoricalCandlesAsync(
            "AAPL",
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UtcNow);

        Assert.Equal(2, candles.Count);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_501NotImplemented_FailsImmediately()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.NotImplemented(),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.GetHistoricalCandlesAsync("AAPL", DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow));

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(HttpStatusCode.NotImplemented, ex.StatusCode);
    }

    [Fact]
    public async Task GetHistoricalCandlesAsync_CancellationDuringRetry_ThrowsOperationCanceledException()
    {
        var handler = new QueuedHttpMessageHandler([
            QueuedResponse.TooManyRequests(retryAfterSeconds: 10),
        ]);
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var provider = new YahooFinanceProvider(client);

        using var cts = new CancellationTokenSource();

#pragma warning disable CS4014 // Not awaiting fire-and-forget task in test
        _ = Task.Delay(100).ContinueWith(
            _ => cts.CancelAsync(),
            TaskContinuationOptions.ExecuteSynchronously);
#pragma warning restore CS4014

        var caught = await Record.ExceptionAsync(() =>
            provider.GetHistoricalCandlesAsync(
                "AAPL",
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UtcNow,
                cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(caught);

        Assert.True(handler.RequestCount >= 1);
    }

    // -----------------------------------------------------------------------
    // Private helper methods
    private static HttpClient CreateMockClient(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new FakeHttpMessageHandler(json, status);
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    // -----------------------------------------------------------------------
    // Inner types (SA1201: inner types after outer type members)
    /// <summary>
    /// A single queued response definition.
    /// </summary>
    private struct QueuedResponse
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string? _jsonContent;
        private readonly int? _retryAfterSeconds;

        public QueuedResponse(
            HttpStatusCode statusCode,
            string? jsonContent = null,
            int? retryAfterSeconds = null)
        {
            _statusCode = statusCode;
            _jsonContent = jsonContent;
            _retryAfterSeconds = retryAfterSeconds;
        }

        public HttpStatusCode StatusCode => _statusCode;

        public string? JsonContent => _jsonContent;

        public int? RetryAfterSeconds => _retryAfterSeconds;

        public static QueuedResponse Ok(string json = "null") => new(HttpStatusCode.OK, json);

        public static QueuedResponse TooManyRequests(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.TooManyRequests, retryAfterSeconds: retryAfterSeconds);

        public static QueuedResponse ServiceUnavailable(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.ServiceUnavailable, retryAfterSeconds: retryAfterSeconds);

        public static QueuedResponse BadRequest() => new(HttpStatusCode.BadRequest);

        public static QueuedResponse RequestTimeout(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.RequestTimeout, retryAfterSeconds: retryAfterSeconds);

        public static QueuedResponse GatewayTimeout(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.GatewayTimeout, retryAfterSeconds: retryAfterSeconds);

        public static QueuedResponse BadGateway(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.BadGateway, retryAfterSeconds: retryAfterSeconds);

        public static QueuedResponse NotImplemented(int? retryAfterSeconds = null) =>
            new(HttpStatusCode.NotImplemented, retryAfterSeconds: retryAfterSeconds);
    }

    /// <summary>
    /// A minimal <see cref="HttpMessageHandler"/> that returns a canned JSON response.
    /// </summary>
    private sealed class FakeHttpMessageHandler(string json, HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// An <see cref="HttpMessageHandler"/> that returns responses from a queued sequence.
    /// Each entry controls the status code, optional Retry-After header, JSON content,
    /// and a delay before responding.
    /// </summary>
    private sealed class QueuedHttpMessageHandler : HttpMessageHandler
    {
        private readonly Queue<QueuedResponse> _queue;
        private int _requestCount = 0;

        public QueuedHttpMessageHandler(IEnumerable<QueuedResponse> responses)
        {
            _queue = new Queue<QueuedResponse>(responses);
        }

        public int RequestCount => _requestCount;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var queued = _queue.Dequeue();
            _requestCount++;

            var response = new HttpResponseMessage(queued.StatusCode)
            {
                Content = new StringContent(queued.JsonContent ?? "{}", Encoding.UTF8, "application/json"),
            };

            if (queued.RetryAfterSeconds.HasValue)
            {
                response.Headers.RetryAfter =
                    new RetryConditionHeaderValue(TimeSpan.FromSeconds(queued.RetryAfterSeconds.Value));
            }

            return Task.FromResult(response);
        }
    }
}
