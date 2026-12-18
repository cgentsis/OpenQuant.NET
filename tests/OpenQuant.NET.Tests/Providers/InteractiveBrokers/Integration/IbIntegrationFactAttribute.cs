using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// A <see cref="FactAttribute"/> that skips the test unless the local Interactive Brokers
/// configuration file exists, is valid, and enables the integration tests.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class IbIntegrationFactAttribute : FactAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IbIntegrationFactAttribute"/> class.
    /// </summary>
    public IbIntegrationFactAttribute()
    {
        if (!IbIntegrationConfigLoader.TryLoad(out _, out string reason))
        {
            Skip = "Interactive Brokers integration test skipped: " + reason;
        }
    }
}
