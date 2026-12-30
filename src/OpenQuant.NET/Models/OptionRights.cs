using System;

namespace OpenQuant.Models;

/// <summary>
/// Bit flags that select one or both option sides.
/// </summary>
[Flags]
public enum OptionRights
{
    /// <summary>No side selected.</summary>
    None = 0,

    /// <summary>Call options.</summary>
    Calls = 1,

    /// <summary>Put options.</summary>
    Puts = 2,

    /// <summary>Both call and put options.</summary>
    All = Calls | Puts,
}
