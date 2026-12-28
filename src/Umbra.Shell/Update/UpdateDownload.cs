using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Umbra.Shell.Update;

/// <summary>Fetches a release's exe to disk and makes sure all of it arrived.</summary>
internal static class UpdateDownload
{
    /// <summary>How long the connection may say nothing before the download is given up.</summary>
    public static readonly TimeSpan Stall = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="path"/>, by way of a <c>.part</c> file,
    /// so a file of that name is always a whole one.
    /// </summary>
    /// <exception cref="InvalidDataException">The size or the hash is not the release's.</exception>
    /// <exception cref="TimeoutException">Nothing arrived for <see cref="Stall"/>.</exception>
    public static async Task SaveAsync(
        Stream source, Release release, string path, IProgress<double>? progress, CancellationToken cancel, TimeSpan? stall = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string part = path + ".part";

        try
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (FileStream file = new(part, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[128 * 1024];
                    long total = 0;

                    while (true)
                    {
                        int read = await ReadAsync(source, buffer, stall ?? Stall, cancel).ConfigureAwait(false);
                        if (read == 0) break;

                        total += read;
                        if (total > release.Size) throw new InvalidDataException("the download is larger than the release");

                        hash.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                        progress?.Report((double)total / release.Size);
                    }

                    if (total != release.Size) throw new InvalidDataException($"got {total} of {release.Size} bytes");
                }

                string sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                if (release.Sha256 is { } wanted && sha != wanted) throw new InvalidDataException("the hash is not the release's");
            }

            File.Move(part, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Cleared at the next start. */ }
            throw;
        }
    }

    // A connection that dies quietly leaves the read waiting for good.
    private static async Task<int> ReadAsync(Stream source, byte[] buffer, TimeSpan stall, CancellationToken cancel)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(stall);
        try
        {
            return await source.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException($"nothing arrived for {stall.TotalSeconds:0} s");
        }
    }
}
