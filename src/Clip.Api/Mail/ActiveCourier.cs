using Clip.Api.Internals;

namespace Clip.Api.Mail;

/// <summary>Which courier carries the mail, and whether an operator chose it.</summary>
/// <param name="Active">The courier in force.</param>
/// <param name="Configured">The courier configuration names.</param>
/// <param name="Override">The operator's choice, or null when configuration's courier stands.</param>
public sealed record CourierChoice(string Active, string Configured, SettingOverride? Override);

public enum CourierChoiceOutcome
{
    /// <summary>The courier asked for is in force.</summary>
    Chosen,

    /// <summary>No courier has that name.</summary>
    Unknown,

    /// <summary>It would reach more people than configuration's courier.</summary>
    Wider
}

/// <summary>
/// The courier that carries the mail: the one configuration names, or one an operator chose in
/// its place in the web app.
/// </summary>
/// <remarks>
/// <para>
/// An operator's choice can only close the valve. It is taken when the courier reaches no more
/// people than configuration's does, so the shredder can be chosen anywhere and Mailgun only
/// where configuration already sends with it. Opening an environment that configuration keeps
/// shut still takes a configuration change and a restart, because a safety valve that can be
/// opened at run time is one that gets opened by accident.
/// </para>
/// <para>
/// The choice is kept in the database, so it survives a restart and every instance reads the
/// same one. It is read each time it is needed: by the worker when it has mail to send, and by
/// each request that asks. A choice that would now reach more people than configuration's
/// courier, because configuration was changed to the shredder after it was made, is ignored.
/// </para>
/// </remarks>
public sealed class ActiveCourier(CourierSettings settings, ISettingOverrideStore overrides)
{
    /// <summary>The setting an operator's choice stands in for.</summary>
    public const string Key = "Clip:Couriers:Active";

    public async Task<CourierChoice> ReadAsync(CancellationToken ct = default)
    {
        var configured = settings.ConfiguredName();
        var chosen = await overrides.FindAsync(Key, ct);
        var name = chosen?.Value.Trim().ToLowerInvariant();

        // A choice naming configuration's own courier changes nothing, which happens when
        // configuration is changed to the courier an operator had already chosen.
        return name is not null && name != configured && Allows(name)
            ? new CourierChoice(name, configured, chosen)
            : new CourierChoice(configured, configured, null);
    }

    /// <summary>The couriers an operator may choose here, configuration's own first.</summary>
    public IReadOnlyList<string> Choices()
    {
        var configured = settings.ConfiguredName();

        return [configured, .. Couriers.Names.Where(x => x != configured && Allows(x))];
    }

    /// <summary>
    /// Puts a courier in force. Choosing configuration's own courier goes back to it, so no
    /// choice is left behind for a later configuration to be measured against.
    /// </summary>
    public async Task<CourierChoiceOutcome> ChooseAsync(
        string courier, string by, DateTime at, CancellationToken ct = default)
    {
        var name = courier.Trim().ToLowerInvariant();

        if (!Couriers.Names.Contains(name))
            return CourierChoiceOutcome.Unknown;

        if (!Allows(name))
            return CourierChoiceOutcome.Wider;

        if (name == settings.ConfiguredName())
            await overrides.RemoveAsync(Key, ct);
        else
            await overrides.SetAsync(new SettingOverride(Key, name, by, at), ct);

        return CourierChoiceOutcome.Chosen;
    }

    /// <summary>Goes back to configuration's courier. False when it was already in force.</summary>
    public Task<bool> ResetAsync(CancellationToken ct = default) => overrides.RemoveAsync(Key, ct);

    /// <summary>Whether a courier reaches no more people than configuration's does.</summary>
    private bool Allows(string courier) =>
        Couriers.Names.Contains(courier)
        && MailReach.Breadth(settings.Reach(courier))
            <= MailReach.Breadth(settings.Reach(settings.ConfiguredName()));
}
