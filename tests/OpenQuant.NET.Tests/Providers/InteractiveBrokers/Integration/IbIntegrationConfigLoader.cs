using System;
using System.IO;
using System.Text.Json;

namespace OpenQuant.Tests.Providers.InteractiveBrokers.Integration;

/// <summary>
/// Loads <see cref="IbIntegrationConfig"/> from <c>interactive-brokers.local.json</c>. Loading never
/// throws: whenever the file is missing, malformed, or disabled, the caller receives a reason that
/// is used as the xUnit skip message.
/// </summary>
internal static class IbIntegrationConfigLoader
{
    /// <summary>The file name expected in the test output folder.</summary>
    internal const string FileName = "interactive-brokers.local.json";

    /// <summary>The committed template that users copy to <see cref="FileName"/>.</summary>
    internal const string ExampleFileName = "interactive-brokers.example.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Gets the configuration path in the test output folder.</summary>
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// Loads the configuration from <see cref="DefaultPath"/>.
    /// </summary>
    /// <param name="config">The loaded configuration when usable.</param>
    /// <param name="reason">Why the integration tests cannot run, or an empty string on success.</param>
    /// <returns><c>true</c> when the integration tests should run.</returns>
    internal static bool TryLoad(out IbIntegrationConfig? config, out string reason) =>
        TryLoad(DefaultPath, out config, out reason);

    /// <summary>
    /// Loads the configuration from an explicit path.
    /// </summary>
    /// <param name="path">The configuration file path.</param>
    /// <param name="config">The loaded configuration when usable.</param>
    /// <param name="reason">Why the integration tests cannot run, or an empty string on success.</param>
    /// <returns><c>true</c> when the integration tests should run.</returns>
    internal static bool TryLoad(string path, out IbIntegrationConfig? config, out string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        config = null;

        if (!File.Exists(path))
        {
            reason = $"'{path}' was not found. Copy '{ExampleFileName}' to '{FileName}' and set \"enabled\" to true (see the README).";
            return false;
        }

        try
        {
            string json = File.ReadAllText(path);
            config = JsonSerializer.Deserialize<IbIntegrationConfig>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            reason = $"'{path}' is not valid JSON: {ex.Message}";
            return false;
        }
        catch (IOException ex)
        {
            reason = $"'{path}' could not be read: {ex.Message}";
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            reason = $"'{path}' could not be read: {ex.Message}";
            return false;
        }

        if (config is null)
        {
            reason = $"'{path}' does not contain a configuration object.";
            return false;
        }

        if (!config.Enabled)
        {
            config = null;
            reason = $"the integration tests are disabled in '{path}' (set \"enabled\" to true).";
            return false;
        }

        string? validationError = config.GetValidationError();
        if (validationError is not null)
        {
            config = null;
            reason = $"'{path}' is invalid: {validationError}";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
