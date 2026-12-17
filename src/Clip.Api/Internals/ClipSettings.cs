using Clip.Api.Attachments;
using Clip.Api.Delivering;
using Clip.Api.Diagnostic;
using Clip.Api.Mail;
using Clip.Api.Operators;

namespace Clip.Api.Internals;

/// <summary>
/// The <c>Clip</c> configuration section.
/// </summary>
/// <remarks>
/// <c>appsettings.json</c> ships every value the API needs as an empty placeholder, and the
/// deployment (or <c>appsettings.work.json</c> on a workstation) fills them in.
/// <see cref="Problems"/> is checked once at startup, so a missing value stops the API with a
/// sentence naming the key instead of surfacing later as a failed request.
/// </remarks>
public sealed class ClipSettings
{
    public DatabaseSettings Database { get; set; } = new();

    public CourierSettings Couriers { get; set; } = new();

    public WorkerSettings Worker { get; set; } = new();

    public AttachmentSettings Attachments { get; set; } = new();

    public HealthSettings Health { get; set; } = new();

    public OperatorSettings Operators { get; set; } = new();

    /// <summary>
    /// Every required value that is missing or wrong, as one sentence each. Empty when the
    /// configuration is complete.
    /// </summary>
    /// <param name="environment">
    /// The environment this instance serves, which decides whether settings meant for a
    /// workstation are allowed.
    /// </param>
    public IReadOnlyList<string> Problems(string environment = "Local")
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(Database.ConnectionString))
            problems.Add("Clip:Database:ConnectionString (PostgreSQL) is not set.");

        problems.AddRange(Couriers.Problems());
        problems.AddRange(Worker.Problems());
        problems.AddRange(Attachments.Problems());
        problems.AddRange(Operators.Problems(environment));

        return problems;
    }
}

public sealed class DatabaseSettings
{
    public string ConnectionString { get; set; } = string.Empty;
}
