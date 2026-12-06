using System.Security.Cryptography;

namespace Clip.Api.Attachments;

/// <summary>
/// The <c>Clip:Attachments</c> configuration section.
/// </summary>
public sealed class AttachmentSettings
{
    /// <summary>
    /// The folder attachment files are kept in. Blank switches attachments off: an upload is
    /// refused, and everything else works.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// The most one dispatch's files may add up to, in megabytes. Mailgun refuses a message
    /// over 25 MB including its body, so this leaves room for the body.
    /// </summary>
    public int MaxTotalMegabytes { get; set; } = 20;

    /// <summary>The most files one dispatch may carry.</summary>
    public int MaxCount { get; set; } = 20;

    public long MaxTotalBytes => MaxTotalMegabytes * 1024L * 1024L;

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();

        if (MaxTotalMegabytes < 1)
            problems.Add($"Clip:Attachments:MaxTotalMegabytes is {MaxTotalMegabytes}; it must be at least 1.");

        if (MaxCount < 1)
            problems.Add($"Clip:Attachments:MaxCount is {MaxCount}; it must be at least 1.");

        return problems;
    }
}

/// <summary>A file that has been written to disk and hashed.</summary>
public sealed record StoredFile(byte[] Sha256, long Size);

/// <summary>
/// Where attachment bytes live: on disk, at <c>{root}/{dispatch id}/{sha-256}</c>.
/// </summary>
/// <remarks>
/// A file is named by the hash of its contents, which settles three things at once. Uploading
/// the same file twice writes it once. A path is built only from a Guid and a hash, so
/// nothing a client sends - a file name least of all - ever becomes part of one. And the name
/// says what the bytes should be, so a damaged file can be told from a good one.
/// </remarks>
public sealed class AttachmentFiles(AttachmentSettings settings)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.Path);

    /// <summary>The path a dispatch's file with this hash is kept at.</summary>
    public string PathFor(Guid dispatchId, byte[] sha256) =>
        Path.Combine(settings.Path, dispatchId.ToString("N"), Convert.ToHexStringLower(sha256));

    /// <summary>
    /// Deletes every file kept for a dispatch. Harmless when there are none.
    /// </summary>
    public void DeleteFor(Guid dispatchId)
    {
        if (!IsConfigured)
            return;

        var folder = Path.Combine(settings.Path, dispatchId.ToString("N"));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    /// <summary>
    /// Writes the stream to disk, stopping with <see cref="FileTooLargeException"/> once it
    /// passes <paramref name="maxBytes"/>.
    /// </summary>
    public async Task<StoredFile> SaveAsync(
        Guid dispatchId, Stream content, long maxBytes, CancellationToken ct = default)
    {
        var folder = Path.Combine(settings.Path, dispatchId.ToString("N"));
        Directory.CreateDirectory(folder);

        // Written under a temporary name and moved into place when complete, so a reader
        // never finds half a file under a hash that promises the whole one.
        var temporary = Path.Combine(folder, $"upload-{Guid.NewGuid():N}.tmp");

        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;

            await using (var file = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > maxBytes)
                        throw new FileTooLargeException();

                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            var sha256 = hash.GetHashAndReset();
            var final = PathFor(dispatchId, sha256);

            if (File.Exists(final))
                File.Delete(temporary);
            else
                File.Move(temporary, final);

            return new StoredFile(sha256, size);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}

public sealed class FileTooLargeException : Exception;
