using Dapper;

using Npgsql;

namespace Clip.Api.Internals;

/// <summary>A value chosen in the web app in place of the one configuration holds.</summary>
/// <param name="Key">The setting's full name, for example <c>Clip:Couriers:Active</c>.</param>
/// <param name="Value">The value in force in place of configuration's.</param>
/// <param name="ChangedBy">Who chose it, as <c>operator/address</c>.</param>
/// <param name="ChangedAt">When, in UTC.</param>
public sealed record SettingOverride(string Key, string Value, string ChangedBy, DateTime ChangedAt);

public interface ISettingOverrideStore
{
    /// <summary>The override of one setting, or null when configuration's value stands.</summary>
    Task<SettingOverride?> FindAsync(string key, CancellationToken ct = default);

    /// <summary>Puts a value in place of configuration's, or replaces the one already there.</summary>
    Task SetAsync(SettingOverride value, CancellationToken ct = default);

    /// <summary>Goes back to configuration's value. False when there was no override.</summary>
    Task<bool> RemoveAsync(string key, CancellationToken ct = default);
}

/// <summary>
/// The <c>setting_override</c> table. It knows nothing of what any setting means: each one
/// that may be overridden decides what it accepts before writing here.
/// </summary>
public sealed class SettingOverrideStore(NpgsqlDataSource dataSource) : ISettingOverrideStore
{
    private const string FindSql = """
        select setting_override_key as Key,
               setting_override_value as Value,
               setting_override_changed_by as ChangedBy,
               setting_override_changed_at as ChangedAt
        from public.setting_override
        where setting_override_key = @key;
        """;

    private const string SetSql = """
        insert into public.setting_override (
            setting_override_key, setting_override_value,
            setting_override_changed_by, setting_override_changed_at)
        values (@Key, @Value, @ChangedBy, @ChangedAt)
        on conflict (setting_override_key) do update
        set setting_override_value = excluded.setting_override_value,
            setting_override_changed_by = excluded.setting_override_changed_by,
            setting_override_changed_at = excluded.setting_override_changed_at;
        """;

    private const string RemoveSql = """
        delete from public.setting_override
        where setting_override_key = @key;
        """;

    public async Task<SettingOverride?> FindAsync(string key, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var row = await connection.QuerySingleOrDefaultAsync<Row>(
            new CommandDefinition(FindSql, new { key }, cancellationToken: ct));

        return row is null
            ? null
            : new SettingOverride(
                row.Key, row.Value, row.ChangedBy, DateTime.SpecifyKind(row.ChangedAt, DateTimeKind.Utc));
    }

    public async Task SetAsync(SettingOverride value, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        await connection.ExecuteAsync(new CommandDefinition(SetSql, value, cancellationToken: ct));
    }

    public async Task<bool> RemoveAsync(string key, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        return await connection.ExecuteAsync(
            new CommandDefinition(RemoveSql, new { key }, cancellationToken: ct)) > 0;
    }

    private sealed class Row
    {
        public string Key { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        public string ChangedBy { get; set; } = string.Empty;

        public DateTime ChangedAt { get; set; }
    }
}
