using Microsoft.Extensions.Configuration;

namespace Clip.Cli.Internals;

/// <summary>
/// The configuration every command reads: the same two files the API reads, then the
/// environment, which wins. On a server, Octopus writes the environment's settings into the
/// CLI's appsettings.json from the same variables it writes into the API's, so the two can
/// never be pointed at different databases.
/// </summary>
internal static class CliConfiguration
{
    public static IConfiguration Load() => new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
        .AddJsonFile("appsettings.work.json", optional: true, reloadOnChange: false)
        .AddEnvironmentVariables()
        .Build();

    /// <summary>
    /// The database connection string, or null when it is not configured.
    /// </summary>
    public static string? ConnectionString(IConfiguration configuration)
    {
        var value = configuration["Clip:Database:ConnectionString"];
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    /// The environment label written into issued keys: <c>Release:Environment</c> reduced to
    /// lowercase letters and digits, so "Local" becomes "local".
    /// </summary>
    public static string EnvironmentLabel(IConfiguration configuration)
    {
        var raw = configuration["Release:Environment"] ?? string.Empty;
        var label = new string(raw.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return label.Length == 0 ? "local" : label;
    }
}
