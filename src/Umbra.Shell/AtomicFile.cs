using System.IO;

namespace Umbra.Shell;

/// <summary>
/// Replaces a text file whole, or leaves it as it was.
/// </summary>
/// <remarks>
/// <c>File.WriteAllLines</c> empties the file before writing it, so a bar that is killed in between
/// (the crash guard ends a hung one, and a PC can lose power) leaves a file cut short, and the next
/// start reads that as the user having no pins or settings. Writing beside it and moving the
/// finished file into place means a reader only ever sees the old one or the new one.
/// </remarks>
internal static class AtomicFile
{
    /// <summary>Writes <paramref name="lines"/> to <paramref name="path"/>. Throws what
    /// <c>File.WriteAllLines</c> would, with the old file untouched.</summary>
    public static void WriteAllLines(string path, IEnumerable<string> lines)
    {
        string temporary = path + ".tmp";

        try
        {
            using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (StreamWriter writer = new(stream, TextEncoding.Utf8, leaveOpen: true))
                    foreach (string line in lines) writer.WriteLine(line);

                // To the disk, not only to Windows: otherwise the move can outlive the contents.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Overwritten next time. */ }
            throw;
        }
    }
}
