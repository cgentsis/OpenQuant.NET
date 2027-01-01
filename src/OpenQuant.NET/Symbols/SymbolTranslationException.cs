namespace OpenQuant.Symbols;

/// <summary>
/// Exception thrown when a symbol translation fails.
/// </summary>
public sealed class SymbolTranslationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SymbolTranslationException"/> class
    /// with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="symbol">The symbol that caused the translation to fail, or <c>null</c>.</param>
    /// <param name="innerException">The exception that is the cause of this error, or <c>null</c>.</param>
    public SymbolTranslationException(
        string message,
        string? symbol = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Symbol = symbol;
    }

    /// <summary>Gets the symbol that caused the translation to fail, or <c>null</c>.</summary>
    public string? Symbol { get; }
}
