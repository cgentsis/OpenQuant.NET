namespace OpenQuant.Providers.InteractiveBrokers;

/// <summary>
/// An <see cref="InvalidOperationException"/> raised when TWS/IB Gateway reports an API error
/// via the <c>error</c> callback, carrying the numeric TWS <see cref="ErrorCode"/>.
/// Inheriting <see cref="InvalidOperationException"/> preserves existing callers and error filters.
/// </summary>
internal sealed class IbApiErrorException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IbApiErrorException"/> class.
    /// </summary>
    /// <param name="errorCode">The TWS error code.</param>
    /// <param name="message">The error message reported by TWS.</param>
    public IbApiErrorException(int errorCode, string message)
        : base($"IB error {errorCode}: {message}")
    {
        ErrorCode = errorCode;
    }

    /// <summary>
    /// Gets the numeric TWS error code.
    /// </summary>
    public int ErrorCode { get; }
}
