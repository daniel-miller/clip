using System.Text.RegularExpressions;

using Clip.Api.Internals;
using Clip.Api.Mail;
using Clip.Api.Operators;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clip.Api.Diagnostic;

/// <summary>
/// What the web app's Settings page shows: every configuration value this environment's API
/// read, from whichever file or environment variable won.
/// </summary>
/// <remarks>
/// <para>
/// Operators only. A secret never leaves the server: a setting whose name says it is a key,
/// a secret, a password or a token is answered with whether it is set and nothing of its
/// value, and a password inside any other value, such as a connection string, is struck out.
/// The rule is by name, so a new secret has to be named like one to be kept back.
/// </para>
/// <para>
/// These are the values as configuration holds them. The API binds most of them once, at
/// startup, so a file edited since shows its new value here before a restart puts it in force.
/// The one exception is the active courier: when an operator chose another in its place, the
/// setting carries that choice as its <see cref="Setting.Override"/>.
/// </para>
/// </remarks>
[Authorize(Policy = OperatorAuthenticationHandler.Policy)]
public sealed partial class SettingsController(
    IConfiguration configuration,
    ReleaseSettings release,
    ActiveCourier courier) : ControllerBase
{
    /// <summary>
    /// The sections that are Clip's own. Configuration also holds every environment variable
    /// of the process, which is the machine's business and not shown.
    /// </summary>
    private static readonly string[] Sections = ["Release", "Clip", "Serilog"];

    [GeneratedRegex("secret|password|pwd|token|credential|key$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"\b(password|pwd)\s*=\s*[^;]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PasswordInValue();

    [GeneratedRegex(@"(://[^/:@\s]+):[^@/\s]+@", RegexOptions.CultureInvariant)]
    private static partial Regex PasswordInUrl();

    public const string Hidden = "***";

    [HttpGet("diagnostic/settings")]
    [ProducesResponseType(typeof(SettingsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SettingsResponse>> Get(CancellationToken cancellationToken)
    {
        var settings = Sections
            .Select(configuration.GetSection)
            .SelectMany(Leaves)
            .Select(Describe)
            .ToList();

        var choice = await courier.ReadAsync(cancellationToken);

        if (choice.Override is not null)
            foreach (var setting in settings.Where(
                x => x.Key.Equals(ActiveCourier.Key, StringComparison.OrdinalIgnoreCase)))
                setting.Override = new SettingOverrideInfo
                {
                    Value = choice.Active,
                    ChangedBy = choice.Override.ChangedBy,
                    ChangedAt = choice.Override.ChangedAt
                };

        return Ok(new SettingsResponse { Environment = release.Environment, Settings = settings });
    }

    /// <summary>Every value under a section, in the order configuration keeps them.</summary>
    private static IEnumerable<IConfigurationSection> Leaves(IConfigurationSection section)
    {
        var children = section.GetChildren().ToList();

        if (children.Count == 0)
        {
            // A section nothing was ever written under is not a setting.
            if (section.Value is not null)
                yield return section;

            yield break;
        }

        foreach (var leaf in children.SelectMany(Leaves))
            yield return leaf;
    }

    private static Setting Describe(IConfigurationSection leaf)
    {
        var value = leaf.Value ?? string.Empty;
        var isSet = !string.IsNullOrWhiteSpace(value);

        if (IsSecret(leaf.Path))
            return new Setting { Key = leaf.Path, Value = null, IsSecret = true, IsSet = isSet };

        value = PasswordInValue().Replace(value, m => $"{m.Groups[1].Value}={Hidden}");
        value = PasswordInUrl().Replace(value, $"$1:{Hidden}@");

        return new Setting { Key = leaf.Path, Value = value, IsSecret = false, IsSet = isSet };
    }

    /// <summary>
    /// Whether the setting is named like a secret. An item of a list takes the list's name,
    /// so every entry under <c>SigningKeys</c> is one.
    /// </summary>
    private static bool IsSecret(string path) =>
        path.Split(':')
            .Where(x => !int.TryParse(x, out _))
            .TakeLast(1)
            .Any(x => SecretName().IsMatch(x.TrimEnd('s')) || SecretName().IsMatch(x));
}

public sealed class SettingsResponse
{
    public string Environment { get; set; } = string.Empty;

    public List<Setting> Settings { get; set; } = [];
}

public sealed class Setting
{
    /// <summary>The setting's full name, its sections joined by colons.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The value, or null for a secret, which is never sent.</summary>
    public string? Value { get; set; }

    public bool IsSecret { get; set; }

    /// <summary>Whether there is a value at all. All that is said of a secret.</summary>
    public bool IsSet { get; set; }

    /// <summary>
    /// The value an operator chose in the web app, in force in place of
    /// <see cref="Value"/>. Null when configuration's value stands.
    /// </summary>
    public SettingOverrideInfo? Override { get; set; }
}

public sealed class SettingOverrideInfo
{
    public string Value { get; set; } = string.Empty;

    /// <summary>Who chose it, as <c>operator/address</c>.</summary>
    public string ChangedBy { get; set; } = string.Empty;

    public DateTime ChangedAt { get; set; }
}
