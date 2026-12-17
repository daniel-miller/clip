namespace Clip.Api.Mail;

/// <summary>
/// Why a message was sent or shredded, in a deployment that does not simply send everything.
/// </summary>
/// <remarks>
/// It is recorded when Clip decides and never worked out afterwards. The allow-list, the
/// always-deliver rules and the courier in force can all change, and the answer to "why did
/// this one arrive" must not change with them.
/// </remarks>
/// <param name="Code">One of the codes named here.</param>
/// <param name="Detail">What the reason turned on, where there is something to name.</param>
public sealed record DeliveryReason(string Code, string? Detail = null)
{
    /// <summary>Sent: the allow-list holds the recipient. The detail is the entry that does.</summary>
    public const string AllowedRecipient = "allowed-recipient";

    /// <summary>
    /// Sent: the recipient is not on the allow-list, and a rule always delivers the client's
    /// mail with this tag. The detail is the tag.
    /// </summary>
    public const string AlwaysDelivered = "always-delivered";

    /// <summary>
    /// Shredded: the recipient is not on the allow-list and no rule covers the message. The
    /// detail is the message's tag, or null when it has none.
    /// </summary>
    public const string NotAllowed = "not-allowed";

    /// <summary>
    /// Shredded: the recipient is not on the allow-list, and the rule for this tag covers only a
    /// dispatch of one message. The detail is how many messages the dispatch holds.
    /// </summary>
    public const string NotAlone = "not-alone";

    /// <summary>Shredded: the shredder is the courier in force, so nothing is sent at all.</summary>
    public const string Shredder = "shredder";

    /// <summary>
    /// Shredded: a client tested the shredder by name. It is no delivery, and the shredder may
    /// not be the courier in force.
    /// </summary>
    public const string ShredderTest = "shredder-test";
}
