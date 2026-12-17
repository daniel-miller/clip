namespace Clip.Api.Mail;

public static class MailAddresses
{
    /// <summary>
    /// Whether the value is one bare address: something, an at sign, something.
    /// </summary>
    /// <remarks>
    /// Not a validator. The courier has the final say on what is deliverable; this only keeps
    /// out what is plainly not a single address - a blank, a list, a display name with angle
    /// brackets - so those are refused when a dispatch is submitted and not one recipient at a
    /// time when it is sent.
    /// </remarks>
    public static bool LooksLikeOne(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 254
        && value.Count(x => x == '@') == 1
        && !value.StartsWith('@')
        && !value.EndsWith('@')
        && !value.Any(x => char.IsWhiteSpace(x) || char.IsControl(x) || x is ',' or ';' or '<' or '>' or '"');

    /// <summary>Whether the address is at the domain, ignoring case.</summary>
    public static bool IsAt(string address, string domain) =>
        address.EndsWith("@" + domain, StringComparison.OrdinalIgnoreCase);
}
