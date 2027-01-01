namespace OpenQuant.Symbols;

/// <summary>
/// Categorizes the type of financial instrument represented by a <see cref="CanonicalInstrument"/>.
/// </summary>
public enum AssetClass
{
    /// <summary>A common equity stock share.</summary>
    Stock,

    /// <summary>A market index (e.g., S&amp;P 500, NASDAQ-100).</summary>
    Index,

    /// <summary>An equity or index option contract.</summary>
    Option,

    /// <summary>A futures contract.</summary>
    Future,

    /// <summary>A foreign exchange currency pair.</summary>
    Forex,

    /// <summary>A cryptocurrency pair.</summary>
    Crypto,
}
