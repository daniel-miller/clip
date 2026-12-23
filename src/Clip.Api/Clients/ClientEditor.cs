using Dapper;

using Npgsql;

namespace Clip.Api.Clients;

public enum ClientEditOutcome
{
    Changed,

    /// <summary>No client has the handle that was asked about.</summary>
    NotFound,

    /// <summary>Another client already has the handle asked for.</summary>
    HandleTaken
}

/// <summary>A client as it is to be after an edit. Every value is already checked and tidied.</summary>
/// <param name="Handle">The handle it is to have: its present one when it is not being renamed.</param>
/// <param name="Name">What people call it.</param>
/// <param name="Domains">Every sending domain it is to have, lower case.</param>
public sealed record ClientEdit(string Handle, string Name, IReadOnlyList<string> Domains);

public interface IClientEditor
{
    /// <summary>Changes a client's name, handle and sending domains together, or none of them.</summary>
    Task<ClientEditOutcome> EditAsync(string handle, ClientEdit edit, CancellationToken ct = default);
}

/// <summary>
/// Editing a client from the web app: its name, its handle and its sending domains.
/// </summary>
/// <remarks>
/// A change is in force from the client's next request: the authentication handler reads the
/// client's row and its domains every time, and nothing holds them in memory. Keys, dispatches
/// and deliveries hang off the client's id, so they follow a client through a change of handle.
/// What does not follow is configuration that names the handle: a rule under
/// <c>Clip:Couriers:AlwaysDeliver</c>. A change made to the client's always-delivered tags in the
/// web app is kept by its id, so that does follow.
/// </remarks>
public sealed class ClientEditor(NpgsqlDataSource dataSource) : IClientEditor
{
    private const string UpdateSql = """
        update public.client
        set client_handle = @newHandle, client_name = @name
        where client_handle = @handle
        returning client_id;
        """;

    private const string RemoveDomainsSql = """
        delete from public.client_domain
        where client_id = @clientId and client_domain_name <> all(@domains);
        """;

    private const string GrantDomainsSql = """
        insert into public.client_domain (client_id, client_domain_name)
        select @clientId, unnest(@domains)
        on conflict do nothing;
        """;

    public async Task<ClientEditOutcome> EditAsync(string handle, ClientEdit edit, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var domains = edit.Domains.ToArray();

        try
        {
            var clientId = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                UpdateSql, new { handle, newHandle = edit.Handle, name = edit.Name }, transaction, cancellationToken: ct));

            if (clientId is null)
                return ClientEditOutcome.NotFound;

            await connection.ExecuteAsync(new CommandDefinition(
                RemoveDomainsSql, new { clientId, domains }, transaction, cancellationToken: ct));

            await connection.ExecuteAsync(new CommandDefinition(
                GrantDomainsSql, new { clientId, domains }, transaction, cancellationToken: ct));

            await transaction.CommitAsync(ct);

            return ClientEditOutcome.Changed;
        }
        catch (PostgresException e) when (e is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_client_handle" })
        {
            return ClientEditOutcome.HandleTaken;
        }
    }
}
