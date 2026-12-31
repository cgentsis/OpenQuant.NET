using System.Net;

namespace OpenQuant.Providers.YahooFinance;

/// <summary>
/// An <see cref="HttpRequestException"/> that carries the failed
/// <see cref="HttpResponseMessage"/> so the retry policy can inspect the status
/// code and the <c>Retry-After</c> header.
/// </summary>
/// <remarks>
/// <see cref="HttpRequestException"/> on .NET 11 no longer exposes the failed
/// response, so the provider throws this internal subclass instead. Callers
/// that only need an <see cref="HttpRequestException"/> (for example, the
/// 401-twice propagation path) are unaffected because this type derives from it.
/// </remarks>
internal sealed class OptionsRequestException : HttpRequestException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OptionsRequestException"/> class.
    /// </summary>
    /// <param name="message">The error message describing the failure.</param>
    /// <param name="statusCode">The HTTP status code of the failed response.</param>
    /// <param name="response">The failed HTTP response. It is disposed by the
    /// provider after this exception is thrown; the status code and headers
    /// remain accessible on the disposed instance.</param>
    public OptionsRequestException(string message, HttpStatusCode statusCode, HttpResponseMessage response)
        : base(message, null, statusCode)
    {
        Response = response;
    }

    /// <summary>
    /// Gets the failed HTTP response that caused this exception.
    /// </summary>
    public HttpResponseMessage Response { get; }
}
