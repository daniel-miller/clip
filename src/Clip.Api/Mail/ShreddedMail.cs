using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clip.Api.Mail;

/// <summary>One shredded message, as a listing shows it.</summary>
public sealed record ShreddedMessage
{
    /// <summary>The file name, which is also how one is asked for.</summary>
    public required string Name { get; init; }

    public required DateTime WrittenAt { get; init; }

    public required long Bytes { get; init; }

    /// <summary>Null on a file whose first line is not the header the shredder writes.</summary>
    public Guid? DeliveryId { get; init; }

    public string? Domain { get; init; }

    public string? From { get; init; }

    public string? To { get; init; }

    public IReadOnlyList<string> Cc { get; init; } = [];

    public IReadOnlyList<string> Bcc { get; init; } = [];

    public string? Subject { get; init; }

    public string? Tag { get; init; }

    /// <summary>
    /// Which of the sender's queues the message came from: the value of the variable this
    /// deployment names in <c>Clip:Couriers:Mailgun:QueueVariable</c>, as an event shows it.
    /// Null when the sender attached none, and on a file written before the shredder kept the
    /// variables.
    /// </summary>
    public string? Queue { get; init; }

    /// <summary>
    /// Why it was shredded, one of the codes of <see cref="DeliveryReason"/>. Null on a file
    /// written before the shredder recorded it.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>What the reason turned on, where there is something to name.</summary>
    public string? ReasonDetail { get; init; }
}

/// <summary>
/// Reads what the shredder wrote.
/// </summary>
/// <remarks>
/// The point of shredding mail and not dropping it is being able to look at it. This is
/// read-only, and it opens only a file whose name the shredder could have written. That check
/// is the whole security surface: a name is otherwise a path, and a path from a request
/// reaches anything the service account can read.
/// </remarks>
public sealed partial class ShreddedMail(CourierSettings settings)
{
    /// <summary>
    /// Exactly what <see cref="ShredderCourier"/> produces: two hex identifiers and nothing
    /// else. An allow-list, so a name that matches cannot express a path at all.
    /// </summary>
    [GeneratedRegex("^[0-9a-fA-F]{32}-[0-9a-fA-F]{32}\\.html$", RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private string? Folder => settings.Shredder.Path;

    /// <summary>Whether the shredder keeps what it shreds. False when it only logs.</summary>
    public bool IsWriting => !string.IsNullOrWhiteSpace(Folder);

    /// <summary>The newest messages first.</summary>
    public IReadOnlyList<ShreddedMessage> Recent(int take)
    {
        if (!IsWriting || !Directory.Exists(Folder!))
            return [];

        return
        [
            .. new DirectoryInfo(Folder!)
                .GetFiles("*.html")
                .Where(x => Named().IsMatch(x.Name))
                .OrderByDescending(x => x.CreationTimeUtc)
                .ThenByDescending(x => x.Name, StringComparer.Ordinal)
                .Take(Math.Max(1, take))
                .Select(x => Describe(x, settings.Mailgun.QueueVariable))
        ];
    }

    /// <summary>
    /// The delivery a shredded file is, read from its name, which the shredder starts with the
    /// delivery's id. Null for a name the shredder could not have written, and for a courier
    /// test, which is no delivery.
    /// </summary>
    public static Guid? DeliveryOf(string name) =>
        Named().IsMatch(name) && Guid.TryParseExact(name[..32], "N", out var id) && id != Guid.Empty
            ? id
            : null;

    /// <summary>The message as it was written, or null when there is no such file.</summary>
    public string? Read(string name)
    {
        var path = Resolve(name);

        try
        {
            return path is null || !File.Exists(path) ? null : File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The full path for a name, or null when the name is not one the shredder could have
    /// written.
    /// </summary>
    private string? Resolve(string name)
    {
        if (!IsWriting || !Named().IsMatch(name))
            return null;

        var folder = Path.GetFullPath(Folder!);
        var path = Path.GetFullPath(Path.Combine(folder, name));

        // The name cannot express a path, and this proves the result stayed inside the folder
        // anyway.
        var inside = path.StartsWith(
            folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

        return inside ? path : null;
    }

    private static ShreddedMessage Describe(FileInfo file, string? queueVariable)
    {
        var described = new ShreddedMessage
        {
            Name = file.Name,
            WrittenAt = file.CreationTimeUtc,
            Bytes = file.Length
        };

        var header = FirstLine(file);

        if (header is null || !header.StartsWith(ShredderCourier.HeaderPrefix, StringComparison.Ordinal))
            return described;

        var json = header[ShredderCourier.HeaderPrefix.Length..].TrimEnd();

        if (json.EndsWith("-->", StringComparison.Ordinal))
            json = json[..^3].TrimEnd();

        try
        {
            var facts = JsonSerializer.Deserialize<Header>(json, Web);

            return facts is null
                ? described
                : described with
                {
                    DeliveryId = facts.DeliveryId,
                    Domain = facts.Domain,
                    From = facts.From,
                    To = facts.To,
                    Cc = facts.Cc ?? [],
                    Bcc = facts.Bcc ?? [],
                    Subject = facts.Subject,
                    Tag = facts.Tag,
                    Queue = QueueOf(facts.Variables, queueVariable),
                    Reason = facts.Reason,
                    ReasonDetail = facts.ReasonDetail
                };
        }
        catch (JsonException)
        {
            // A file somebody edited. It is still readable, so it is still listed.
            return described;
        }
    }

    /// <summary>The value of the queue's variable, matched as exactly as an event's is.</summary>
    private static string? QueueOf(Dictionary<string, string>? variables, string? queueVariable) =>
        string.IsNullOrWhiteSpace(queueVariable)
        || variables is null
        || !variables.TryGetValue(queueVariable.Trim(), out var queue)
        || queue.Length == 0
            ? null
            : queue;

    /// <summary>The first line only: a listing of 500 files does not read 500 documents.</summary>
    private static string? FirstLine(FileInfo file)
    {
        try
        {
            using var reader = file.OpenText();

            return reader.ReadLine();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record Header(
        Guid? DeliveryId, string? Domain, string? From, string? To, string[]? Cc, string[]? Bcc,
        string? Subject, string? Tag, Dictionary<string, string>? Variables, string? Reason,
        string? ReasonDetail);
}
