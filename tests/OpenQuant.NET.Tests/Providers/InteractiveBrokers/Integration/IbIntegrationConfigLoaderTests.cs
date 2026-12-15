using System;
using System.IO;
using Xunit;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

public sealed class IbIntegrationConfigLoaderTests
{
    [Fact]
    public void TryLoad_MissingFile_ReturnsFalseWithCopyHint()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), IbIntegrationConfigLoader.FileName);

        bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

        Assert.False(loaded);
        Assert.Null(config);
        Assert.Contains("was not found", reason, StringComparison.Ordinal);
        Assert.Contains(IbIntegrationConfigLoader.ExampleFileName, reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TryLoad_DisabledConfig_ReturnsFalseWithEnabledHint()
    {
        WithConfigFile("{\"enabled\": false, \"port\": 4002}", path =>
        {
            bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

            Assert.False(loaded);
            Assert.Null(config);
            Assert.Contains("disabled", reason, StringComparison.Ordinal);
            Assert.Contains("\"enabled\"", reason, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void TryLoad_MalformedJson_ReturnsFalseWithPath()
    {
        WithConfigFile("{ not json", path =>
        {
            bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

            Assert.False(loaded);
            Assert.Null(config);
            Assert.Contains(path, reason, StringComparison.Ordinal);
            Assert.Contains("not valid JSON", reason, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void TryLoad_InvalidPort_ReturnsFalseWithValidationError()
    {
        WithConfigFile("{\"enabled\": true, \"port\": 0}", path =>
        {
            bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

            Assert.False(loaded);
            Assert.Null(config);
            Assert.Contains("port must be between 1 and 65535", reason, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void TryLoad_EnabledConfig_MapsEveryValue()
    {
        const string Json = """
            {
              "enabled": true,
              "host": "gateway.example",
              "port": 7497,
              "clientId": 42,
              "accountId": " DU1234567 ",
              "connectTimeoutSeconds": 3,
              "requestTimeoutSeconds": 12,
              "requireHoldings": true,
              "requireOpenOrders": true,
              "requireTrades": true
            }
            """;

        WithConfigFile(Json, path =>
        {
            bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

            Assert.True(loaded, reason);
            Assert.NotNull(config);
            Assert.Equal(string.Empty, reason);
            Assert.True(config.Enabled);
            Assert.Equal("gateway.example", config.Host);
            Assert.Equal(7497, config.Port);
            Assert.Equal(42, config.ClientId);
            Assert.Equal(TimeSpan.FromSeconds(3), config.ConnectTimeout);
            Assert.Equal(TimeSpan.FromSeconds(12), config.RequestTimeout);
            Assert.True(config.RequireHoldings);
            Assert.True(config.RequireOpenOrders);
            Assert.True(config.RequireTrades);

            var connection = config.ToConnectionInfo();
            Assert.Equal("gateway.example", connection.Host);
            Assert.Equal(7497, connection.Port);
            Assert.Equal(42, connection.ClientId);

            // The account id is trimmed before it is used.
            Assert.Equal("DU1234567", connection.AccountId);
        });
    }

    [Fact]
    public void TryLoad_WithoutAccountId_UsesLoggedInAccount()
    {
        WithConfigFile("{\"enabled\": true, \"port\": 4002}", path =>
        {
            bool loaded = IbIntegrationConfigLoader.TryLoad(path, out IbIntegrationConfig? config, out string reason);

            Assert.True(loaded, reason);
            Assert.NotNull(config);
            Assert.Null(config.ToConnectionInfo().AccountId);
        });
    }

    private static void WithConfigFile(string json, Action<string> assertion)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("openquant-ib-config-");

        try
        {
            string path = Path.Combine(directory.FullName, IbIntegrationConfigLoader.FileName);
            File.WriteAllText(path, json);
            assertion(path);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
