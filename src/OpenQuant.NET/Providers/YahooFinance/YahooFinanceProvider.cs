using System.Net;
using System.Text.Json;
using OpenQuant.Infrastructure;
using OpenQuant.Models;
using OpenQuant.Providers.YahooFinance.Dto;
using OpenQuant.Symbols;

namespace OpenQuant.Providers.YahooFinance;

/// <summary>
/// A <see cref="IMarketDataProvider"/> and <see cref="IOptionsProvider"/> that retrieves
/// OHLCV candle data and option premium prices from Yahoo Finance.
/// Uses the public v8 chart API for candles and the v7 options API for option quotes.
/// </summary>
public sealed class YahooFinanceProvider : ICanonicalMarketDataProvider, IOptionsProvider
{
    /// <summary>
    /// Browser-like User-Agent header required by Yahoo's crumb and option endpoints (they return 429 otherwise).
    /// </summary>
    private const string OptionsBrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Uri DefaultBaseUri = new("https://query1.finance.yahoo.com/v8/finance/chart");
    private static readonly Uri CookieUrl = new("https://fc.yahoo.com");

    private readonly HttpClient _httpClient;
    private readonly Uri _baseUri;
    private readonly RetryOptions _retryOptions;
    private readonly ISymbolTranslator _translator;

    /// <summary>
    /// Initializes a new instance of the <see cref="YahooFinanceProvider"/> class.
    /// The caller is responsible for configuring and disposing the client.
    /// </summary>
    /// <param name="httpClient">The <see cref="HttpClient"/> used to call the Yahoo Finance API.</param>
    /// <param name="baseUri">Optional base URI override for the Yahoo Finance chart API.</param>
    /// <param name="retryOptions">Optional retry policy configuration. Defaults to a new <see cref="RetryOptions"/>.</param>
    /// <param name="translator">Optional translator for canonical symbol resolution. Defaults to <see cref="DefaultSymbolTranslator"/> when <c>null</c>.</param>
    public YahooFinanceProvider(HttpClient httpClient, Uri? baseUri = null, RetryOptions? retryOptions = null, ISymbolTranslator? translator = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _baseUri = baseUri ?? DefaultBaseUri;
        _retryOptions = retryOptions ?? new RetryOptions();
        _translator = translator ?? DefaultSymbolTranslator.Instance;
    }

    /// <summary>
    /// Gets the display name of this data provider. Always returns <c>"Yahoo Finance"</c>.
    /// </summary>
    public string Name => "Yahoo Finance";

    /// <summary>
    /// Gets or sets the clock function used for DTE computation.
    /// Defaults to <see cref="DateTime.UtcNow"/>.
    /// </summary>
    /// <remarks>
    /// Internal test seam: unit tests replace this with a fixed value to pin
    /// the "current" date for deterministic DTE assertions.
    /// </remarks>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// Retrieves historical daily candles for the given symbol from Yahoo Finance
    /// within the specified date range using the v8 chart API.
    /// </summary>
    /// <param name="symbol">The ticker symbol (e.g. <c>"AAPL"</c>).</param>
    /// <param name="from">Start of the date range (inclusive).</param>
    /// <param name="to">End of the date range (inclusive).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of <see cref="Candle"/> objects ordered by timestamp.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="symbol"/> is null or whitespace.</exception>
    /// <exception cref="HttpRequestException">Thrown when the API returns an error or null response.</exception>
    public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        string symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        var period1 = from.ToUnixTimeSeconds();
        var period2 = to.ToUnixTimeSeconds();
        var url = $"{_baseUri}/{Uri.EscapeDataString(symbol)}?period1={period1}&period2={period2}&interval=1d&events=history";

        var response = await _httpClient.GetFromJsonAsync<YahooChartResponse>(url, cancellationToken)
            ?? throw new HttpRequestException("Received null response from Yahoo Finance.");

        return ParseCandles(response);
    }

    /// <summary>
    /// Retrieves the most recent <paramref name="count"/> trading-day candles up to and including
    /// the specified <paramref name="asOf"/> date from Yahoo Finance. Fetches extra calendar days
    /// to account for weekends and holidays, then trims to the requested count.
    /// </summary>
    /// <param name="symbol">The ticker symbol (e.g. <c>"AAPL"</c>).</param>
    /// <param name="asOf">The reference date (inclusive upper bound).</param>
    /// <param name="count">The number of trading-day candles to retrieve.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of up to <paramref name="count"/> candles ordered by timestamp.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="symbol"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="count"/> is less than 1.</exception>
    /// <exception cref="HttpRequestException">Thrown when the API returns an error or null response.</exception>
    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(
        string symbol,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        // Fetch ~1.5× calendar days to account for weekends/holidays (≈5 trading days per 7 calendar days).
        var calendarDays = (int)Math.Ceiling(count * 1.5) + 10;
        var from = asOf.AddDays(-calendarDays);

        var candles = await GetHistoricalCandlesAsync(symbol, from, asOf, cancellationToken);

        if (candles.Count <= count)
        {
            return candles;
        }

        return candles.Skip(candles.Count - count).ToList().AsReadOnly();
    }

    /// <summary>
    /// Retrieves the latest daily candle for the given symbol from Yahoo Finance
    /// using the v8 chart API with a <c>1d</c> range.
    /// </summary>
    /// <param name="symbol">The ticker symbol (e.g. <c>"MSFT"</c>).</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The latest <see cref="Candle"/>, or <see langword="null"/> if no data is available.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="symbol"/> is null or whitespace.</exception>
    /// <exception cref="HttpRequestException">Thrown when the API returns an error or null response.</exception>
    public async Task<Candle?> GetLatestCandleAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        var url = $"{_baseUri}/{Uri.EscapeDataString(symbol)}?range=1d&interval=1d&events=history";

        var response = await _httpClient.GetFromJsonAsync<YahooChartResponse>(url, cancellationToken)
            ?? throw new HttpRequestException("Received null response from Yahoo Finance.");

        var candles = ParseCandles(response);
        return candles.Count > 0 ? candles[^1] : null;
    }

    /// <summary>
    /// Retrieves option premium quotes for the given underlying <paramref name="symbol"/>.
    /// </summary>
    /// <param name="symbol">The underlying ticker symbol (e.g. "AAPL").</param>
    /// <param name="scope">Optional scope filter. A <c>null</c> value returns all expiries,
    /// all strikes, and both call and put sides.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A read-only list of option quotes ordered by expiry then strike.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="symbol"/> is null or whitespace.</exception>
    public async Task<IReadOnlyList<OptionQuote>> GetOptionPricesAsync(
        string symbol,
        OptionScope? scope = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        cancellationToken.ThrowIfCancellationRequested();

        var response = await Retry.RunAsync(
            token => FetchOptionChainAsync(symbol, token),
            IsTransient,
            _retryOptions,
            ParseRetryAfter,
            cancellationToken);

        return MapAndFilter(response, symbol, scope);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        CanonicalInstrument instrument,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        var yahooSymbol = _translator.ToYahooSymbol(instrument);
        return await GetHistoricalCandlesAsync(yahooSymbol, from, to, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(
        CanonicalInstrument instrument,
        DateTimeOffset asOf,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var yahooSymbol = _translator.ToYahooSymbol(instrument);
        return await GetCandlesAsync(yahooSymbol, asOf, count, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Candle?> GetLatestCandleAsync(
        CanonicalInstrument instrument,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instrument);

        var yahooSymbol = _translator.ToYahooSymbol(instrument);
        return await GetLatestCandleAsync(yahooSymbol, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsTransient(Exception ex)
    {
        if (ex is not HttpRequestException)
        {
            return false;
        }

        // A plain HttpRequestException from HttpClient is a transport-level error
        // (connection refused, timeout, DNS failure, etc.) — transient.
        if (ex is not OptionsRequestException optionsEx)
        {
            return true;
        }

        var code = (int)optionsEx.Response.StatusCode;
        return code == (int)HttpStatusCode.TooManyRequests || (code >= 500 && code <= 599);
    }

    private static TimeSpan? ParseRetryAfter(Exception ex)
    {
        var retryAfter = (ex as OptionsRequestException)?.Response?.Headers.RetryAfter;

        if (retryAfter?.Delta is { } delta)
        {
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        if (retryAfter?.Date is { } date)
        {
            var delay = date - DateTime.UtcNow;
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }

        return null;
    }

    private static void ProcessContracts(
        List<YahooOptionContract>? contracts,
        DateTime? entryExpiry,
        OptionRight right,
        string symbol,
        OptionScope? scope,
        DateTime now,
        List<OptionQuote> quotes)
    {
        if (contracts is null)
        {
            return;
        }

        // Side filter.
        if (scope?.Right is { } rightFlags)
        {
            var wantCalls = (rightFlags & OptionRights.Calls) == OptionRights.Calls;
            var wantPuts = (rightFlags & OptionRights.Puts) == OptionRights.Puts;
            if (right == OptionRight.Call && !wantCalls)
            {
                return;
            }

            if (right == OptionRight.Put && !wantPuts)
            {
                return;
            }
        }

        foreach (var contract in contracts)
        {
            // Skip contracts with null symbol or strike.
            if (string.IsNullOrWhiteSpace(contract.ContractSymbol) || contract.Strike is null)
            {
                continue;
            }

            // Resolve the expiry: prefer the entry-level ExpirationDate, then the contract's
            // own Expiration (unix seconds). LastTradeDate is only a last-resort fallback.
            DateTime expiry;
            if (entryExpiry is { } resolvedExpiry)
            {
                expiry = resolvedExpiry;
            }
            else if (contract.Expiration is { } expirationSeconds)
            {
                expiry = DateTimeOffset.FromUnixTimeSeconds(expirationSeconds).UtcDateTime;
            }
            else if (contract.LastTradeDate is { } lastTradeDate)
            {
                expiry = DateTimeOffset.FromUnixTimeSeconds(lastTradeDate).UtcDateTime;
            }
            else
            {
                // No expiry information at all — skip the contract.
                continue;
            }

            // DTE filter (inclusive bounds).
            var dte = ExpiryDays.DaysToExpiry(expiry, now);
            if (scope?.MinExpiryDays is { } minDte && dte < minDte)
            {
                continue;
            }

            if (scope?.MaxExpiryDays is { } maxDte && dte > maxDte)
            {
                continue;
            }

            // Strike filter.
            if (scope?.MinStrike is { } minStrike && contract.Strike.Value < minStrike)
            {
                continue;
            }

            if (scope?.MaxStrike is { } maxStrike && contract.Strike.Value > maxStrike)
            {
                continue;
            }

            // Skip contracts where bid, ask, AND last are all null.
            if (contract.Bid is null && contract.Ask is null && contract.LastPrice is null)
            {
                continue;
            }

            quotes.Add(new OptionQuote(
                symbol,
                contract.ContractSymbol,
                contract.Strike.Value,
                expiry,
                right,
                contract.Bid,
                contract.Ask,
                contract.LastPrice));
        }
    }

    private static List<Candle> ParseCandles(YahooChartResponse response)
    {
        var chart = response.Chart;

        if (chart.Error is { } error)
        {
            throw new HttpRequestException($"Yahoo Finance error: {error.Code} – {error.Description}");
        }

        var result = chart.Result?.FirstOrDefault();
        var timestamps = result?.Timestamp;
        var quote = result?.Indicators.Quote?.FirstOrDefault();

        if (timestamps is null || quote is null)
        {
            return [];
        }

        var candles = new List<Candle>(timestamps.Count);

        for (var i = 0; i < timestamps.Count; i++)
        {
            var open = quote.Open?.ElementAtOrDefault(i);
            var high = quote.High?.ElementAtOrDefault(i);
            var low = quote.Low?.ElementAtOrDefault(i);
            var close = quote.Close?.ElementAtOrDefault(i);
            var volume = quote.Volume?.ElementAtOrDefault(i);

            // Skip entries with missing data.
            if (open is null || high is null || low is null || close is null || volume is null)
            {
                continue;
            }

            candles.Add(new Candle
            {
                Timestamp = DateTimeOffset.FromUnixTimeSeconds(timestamps[i]),
                Open = open.Value,
                High = high.Value,
                Low = low.Value,
                Close = close.Value,
                Volume = volume.Value,
            });
        }

        return candles;
    }

    private async Task<YahooOptionChainResponse> FetchOptionChainAsync(string symbol, CancellationToken token)
    {
        var host = _baseUri.GetLeftPart(UriPartial.Authority);

        // Step 1: Cookie request.
        await GetCookieAsync(token).ConfigureAwait(false);

        // Step 2: Crumb request.
        var crumb = await GetCrumbAsync(host, token).ConfigureAwait(false);

        // Step 3: Options request.
        var optionsUrl = $"{host}/v7/finance/options/{Uri.EscapeDataString(symbol)}?crumb={Uri.EscapeDataString(crumb)}";
        var response = await SendOptionsGetAsync(optionsUrl, token).ConfigureAwait(false);

        // Step 4: 401 refresh.
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // Refresh cookie and crumb, then retry once.
            response.Dispose();
            await GetCookieAsync(token).ConfigureAwait(false);
            crumb = await GetCrumbAsync(host, token).ConfigureAwait(false);
            optionsUrl = $"{host}/v7/finance/options/{Uri.EscapeDataString(symbol)}?crumb={Uri.EscapeDataString(crumb)}";
            response = await SendOptionsGetAsync(optionsUrl, token).ConfigureAwait(false);
        }

        try
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new OptionsRequestException(
                    $"Options request failed: {response.StatusCode}",
                    response.StatusCode,
                    response);
            }

            var result = await response.Content.ReadFromJsonAsync<YahooOptionChainResponse>(token)
                ?? throw new HttpRequestException("Received null response from Yahoo Finance options endpoint.");

            return result;
        }
        finally
        {
            response.Dispose();
        }
    }

    private async Task GetCookieAsync(CancellationToken token)
    {
        // The cookie request is expected to return 404; the point is the Set-Cookie header.
        using var response = await SendOptionsGetAsync(CookieUrl.ToString(), token).ConfigureAwait(false);
    }

    private async Task<string> GetCrumbAsync(string host, CancellationToken token)
    {
        var crumbUrl = $"{host}/v1/test/getcrumb";
        var response = await SendOptionsGetAsync(crumbUrl, token).ConfigureAwait(false);

        // 401 means the cookie is stale — refresh and retry once.
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            await GetCookieAsync(token).ConfigureAwait(false);
            response = await SendOptionsGetAsync(crumbUrl, token).ConfigureAwait(false);
        }

        try
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new OptionsRequestException(
                    $"Crumb request failed: {response.StatusCode}",
                    response.StatusCode,
                    response);
            }

            return (await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)).Trim();
        }
        finally
        {
            response.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendOptionsGetAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", OptionsBrowserUserAgent);
        return await _httpClient.SendAsync(request, token).ConfigureAwait(false);
    }

    private IReadOnlyList<OptionQuote> MapAndFilter(YahooOptionChainResponse response, string symbol, OptionScope? scope)
    {
        var results = response.OptionChain?.Result;
        if (results is null)
        {
            return [];
        }

        var firstResult = results.FirstOrDefault();
        if (firstResult is null)
        {
            return [];
        }

        var expirations = firstResult.Options;
        if (expirations is null)
        {
            return [];
        }

        var now = Now();
        var quotes = new List<OptionQuote>();

        foreach (var expiryEntry in expirations)
        {
            // Prefer the entry-level ExpirationDate (Unix seconds, UTC). When absent,
            // fall back per-contract to Expiration, then LastTradeDate.
            DateTime? entryExpiry = expiryEntry.ExpirationDate is { } entryExpirationSeconds
                ? DateTimeOffset.FromUnixTimeSeconds(entryExpirationSeconds).UtcDateTime
                : null;

            ProcessContracts(expiryEntry.Calls, entryExpiry, OptionRight.Call, symbol, scope, now, quotes);
            ProcessContracts(expiryEntry.Puts, entryExpiry, OptionRight.Put, symbol, scope, now, quotes);
        }

        // Sort by expiry, then strike, then right (Call before Put).
        quotes.Sort(OptionQuoteComparer.Default);

        return quotes.AsReadOnly();
    }
}
