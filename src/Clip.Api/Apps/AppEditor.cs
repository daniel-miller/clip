using Dapper;

using Npgsql;

namespace Clip.Api.Apps;

public enum AppEditOutcome
{
    Changed,

    /// <summary>No app has the handle that was asked about.</summary>
    NotFound,

    /// <summary>Another app already has the handle asked for.</summary>
    HandleTaken
}

/// <summary>An app as it is to be after an edit. Every value is already checked and tidied.</summary>
/// <param name="Handle">The handle it is to have: its present one when it is not being renamed.</param>
/// <param name="Name">What people call it.</param>
/// <param name="Domains">Every sending domain it is to have, lower case.</param>
public sealed record AppEdit(string Handle, string Name, IReadOnlyList<string> Domains);

public interface IAppEditor
{
    /// <summary>Changes an app's name, handle and sending domains together, or none of them.</summary>
    Task<AppEditOutcome> EditAsync(string handle, AppEdit edit, CancellationToken ct = default);
}

/// <summary>
/// Editing an app from the web app: its name, its handle and its sending domains.
/// </summary>
/// <remarks>
/// A change is in force from the app's next request: the authentication handler reads the
/// app's row and its domains every time, and nothing holds them in memory. Keys, mailouts
/// and deliveries hang off the app's id, so they follow an app through a change of handle.
/// What does not follow is configuration that names the handle: a rule under
/// <c>Clip:Couriers:AlwaysDeliver</c>. A change made to the app's always-delivered tags in the
/// web app is kept by its id, so that does follow.
/// </remarks>
public sealed class AppEditor(NpgsqlDataSource dataSource) : IAppEditor
{
    private const string UpdateSql = """
        update public.app
        set app_handle = @newHandle, app_name = @name
        where app_handle = @handle
        returning app_id;
        """;

    private const string RemoveDomainsSql = """
        delete from public.app_domain
        where app_id = @appId and app_domain_name <> all(@domains);
        """;

    private const string GrantDomainsSql = """
        insert into public.app_domain (app_id, app_domain_name)
        select @appId, unnest(@domains)
        on conflict do nothing;
        """;

    public async Task<AppEditOutcome> EditAsync(string handle, AppEdit edit, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var domains = edit.Domains.ToArray();

        try
        {
            var appId = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                UpdateSql, new { handle, newHandle = edit.Handle, name = edit.Name }, transaction, cancellationToken: ct));

            if (appId is null)
                return AppEditOutcome.NotFound;

            await connection.ExecuteAsync(new CommandDefinition(
                RemoveDomainsSql, new { appId, domains }, transaction, cancellationToken: ct));

            await connection.ExecuteAsync(new CommandDefinition(
                GrantDomainsSql, new { appId, domains }, transaction, cancellationToken: ct));

            await transaction.CommitAsync(ct);

            return AppEditOutcome.Changed;
        }
        catch (PostgresException e) when (e is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_app_handle" })
        {
            return AppEditOutcome.HandleTaken;
        }
    }
}
