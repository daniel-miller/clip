using Clip.Api.Attachments;
using Clip.Api.Delivering;

using Dapper;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Npgsql;

namespace Clip.Api.Diagnostic;

/// <summary>
/// The <c>Clip:Health</c> configuration section: what the readiness check holds Clip to.
/// </summary>
public sealed class HealthSettings
{
    /// <summary>
    /// Folders whose drives must keep free space, besides the attachments folder, which is
    /// always checked when it is configured. Name the drive the database lives on here.
    /// </summary>
    public List<string> Volumes { get; set; } = [];

    /// <summary>The least free space each of those drives may have.</summary>
    public int MinFreeGigabytes { get; set; } = 5;

    /// <summary>How long a delivery may be due and unsent before that counts as a fault.</summary>
    public int OverdueMinutes { get; set; } = 15;
}

/// <summary>When the worker last went round its loop.</summary>
public sealed class WorkerHeartbeat
{
    private long _ticks;

    public DateTime? LastPassAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _ticks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    public void Beat(DateTime now) => Interlocked.Exchange(ref _ticks, now.Ticks);
}

public sealed record ReadinessCheck(string Name, bool Ok, string Detail);

public sealed class ReadinessResponse
{
    public string Status { get; set; } = string.Empty;

    public List<ReadinessCheck> Checks { get; set; } = [];
}

/// <summary>
/// Whether Clip can do its job right now, as opposed to merely being up.
/// </summary>
/// <remarks>
/// <para>
/// <c>diagnostic/health</c> answers as long as the process runs, and touches nothing, so a
/// probe never makes an outage worse. This is the other question: is the database there, is
/// the worker going round, is mail going out when it is due, is there room on the disks. It is
/// what the watchdog task on the server asks every few minutes.
/// </para>
/// <para>
/// Anonymous, like health, because the watchdog holds no client key. It says which check
/// failed and a number, and nothing about any dispatch or recipient.
/// </para>
/// </remarks>
[AllowAnonymous]
public sealed class ReadinessController(
    NpgsqlDataSource dataSource,
    HealthSettings health,
    WorkerSettings worker,
    WorkerHeartbeat heartbeat,
    AttachmentSettings attachments,
    TimeProvider clock) : ControllerBase
{
    [HttpGet("diagnostic/ready")]
    [ProducesResponseType(typeof(ReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ReadinessResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ReadinessResponse>> Ready(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var checks = new List<ReadinessCheck>();

        checks.AddRange(await DatabaseAsync(now, cancellationToken));
        checks.Add(Worker(now));
        checks.AddRange(Disks());

        var ready = checks.All(x => x.Ok);

        var response = new ReadinessResponse { Status = ready ? "ready" : "not ready", Checks = checks };

        return ready ? Ok(response) : StatusCode(StatusCodes.Status503ServiceUnavailable, response);
    }

    /// <summary>
    /// The database answers, and nothing has been due for longer than it should take to send.
    /// </summary>
    private async Task<IReadOnlyList<ReadinessCheck>> DatabaseAsync(DateTime now, CancellationToken ct)
    {
        const string overdueSql = """
            select count(*)::int
            from public.delivery v
            join public.dispatch d on d.dispatch_id = v.dispatch_id
            where v.delivery_status = 'pending'
              and d.dispatch_state = 'ready'
              and greatest(v.delivery_next_attempt_at, coalesce(d.dispatch_send_at, v.delivery_next_attempt_at))
                  < @overdueSince;
            """;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            await using var connection = await dataSource.OpenConnectionAsync(timeout.Token);

            var overdue = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                overdueSql, new { overdueSince = now.AddMinutes(-health.OverdueMinutes) },
                cancellationToken: timeout.Token));

            return
            [
                new("database", true, "Answering."),
                new("overdue", overdue == 0, overdue == 0
                    ? "Nothing is overdue."
                    : $"{overdue} delivery(ies) have been due for more than {health.OverdueMinutes} minutes.")
            ];
        }
        catch (Exception ex) when (ex is NpgsqlException or OperationCanceledException or TimeoutException)
        {
            return [new("database", false, $"Not answering: {ex.GetType().Name}.")];
        }
    }

    private ReadinessCheck Worker(DateTime now)
    {
        if (!worker.Enabled)
            return new("worker", true, "Switched off for this instance.");

        // Generous on purpose: one pass can hold a slow batch, and a watchdog that restarts a
        // worker in the middle of a batch causes the duplicates it exists to prevent.
        var limit = TimeSpan.FromSeconds(Math.Max(120, worker.PollSeconds * 6));

        return heartbeat.LastPassAt is { } last && now - last <= limit
            ? new("worker", true, $"Last went round {(now - last).TotalSeconds:n0} seconds ago.")
            : new("worker", false, heartbeat.LastPassAt is null
                ? "Has not gone round since the API started."
                : $"Last went round {(now - heartbeat.LastPassAt.Value).TotalMinutes:n0} minutes ago.");
    }

    private IEnumerable<ReadinessCheck> Disks()
    {
        var folders = new List<string>(health.Volumes);
        if (!string.IsNullOrWhiteSpace(attachments.Path))
            folders.Add(attachments.Path);

        // One check per drive, however many folders name it.
        var roots = folders
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetPathRoot(Path.GetFullPath(x)))
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            ReadinessCheck check;
            try
            {
                var free = new DriveInfo(root!).AvailableFreeSpace / (1024.0 * 1024 * 1024);
                check = new($"disk {root}", free >= health.MinFreeGigabytes,
                    $"{free:n1} GB free; {health.MinFreeGigabytes} GB is the least allowed.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                check = new($"disk {root}", false, $"Could not be read: {ex.GetType().Name}.");
            }

            yield return check;
        }
    }
}
