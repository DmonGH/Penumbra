using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>
/// Decides whether a downloaded exe may replace this one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Signed by whoever signed the copy that is running.</b> Windows has to find the signature
/// valid, and its publisher has to be this exe's own. The name is read off the running file rather
/// than written here, and compared as a name rather than a certificate, because the certificate is
/// renewed every year and an update signed with the next one must still be accepted.
/// </para>
/// <para>
/// A copy with no signature of its own, which is every build of this fork, has no publisher to
/// compare with and goes by the release's hash. See <see cref="Refusal"/>.
/// </para>
/// </remarks>
internal static class UpdateSignature
{
    /// <summary>The publisher in a file's signature, or null when it is unsigned or Windows does not accept it.</summary>
    public static string? PublisherOf(string path)
    {
        int result = Verify(path);

        // Revocation could not be looked up, which is a network that blocks it, not a bad file.
        if (result is not (0 or RevocationOffline or RevocationFailure))
        {
            BringUpLog.Write($"update: {Path.GetFileName(path)} has no valid signature (0x{result:X8})");
            return null;
        }

        try
        {
#pragma warning disable SYSLIB0057 // The replacement does not read a certificate out of a signed file.
            using X509Certificate2 certificate = new(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            string name = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            return name.Length == 0 ? null : name;
        }
        catch (CryptographicException e)
        {
            BringUpLog.Write(e, "update: could not read the signer");
            return null;
        }
    }

    /// <summary>
    /// Why a download may not replace this copy, or null when it may.
    /// </summary>
    /// <param name="own">Who signed this copy, null when nobody did.</param>
    /// <param name="publisher">Who signed the download.</param>
    /// <param name="sha256">The hash GitHub gives for it, which it has already been checked against.</param>
    /// <remarks>
    /// A signed copy takes only its own publisher's. This fork's builds are not signed, so an
    /// unsigned copy goes by the hash instead: what arrived is what the fork's release holds. That
    /// trusts whoever can publish a release there, which a signature would not.
    /// </remarks>
    public static string? Refusal(string? own, string? publisher, string? sha256)
    {
        if (own is not null) return IsSamePublisher(own, publisher) ? null : $"its publisher is '{publisher}'";

        return sha256 is null ? "it is not signed and GitHub gives no hash for it" : null;
    }

    /// <summary>Whether <paramref name="publisher"/> may replace a copy published by <paramref name="own"/>.</summary>
    public static bool IsSamePublisher(string? own, string? publisher) =>
        !string.IsNullOrEmpty(own) && string.Equals(own, publisher, StringComparison.Ordinal);

    /// <summary>
    /// The version stamped into a file. Checked as well as the signature, because an older release
    /// is signed just as well, and offered under a newer number it would be a downgrade.
    /// </summary>
    public static Version? VersionOf(string path) =>
        ReleaseFeed.ParseVersion(FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0]);

    private const int RevocationOffline = unchecked((int)0x80092013);
    private const int RevocationFailure = unchecked((int)0x800B010E);

    private static int Verify(string path)
    {
        IntPtr pathPointer = Marshal.StringToHGlobalUni(path);
        IntPtr filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoNative>());
        try
        {
            Marshal.StructureToPtr(new FileInfoNative
            {
                Size = (uint)Marshal.SizeOf<FileInfoNative>(),
                Path = pathPointer,
            }, filePointer, fDeleteOld: false);

            TrustData data = new()
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = 2,           // none
                RevocationChecks = 1,   // the whole chain
                UnionChoice = 1,        // a file
                File = filePointer,
                StateAction = 1,        // verify, and keep the state to be closed below
            };

            Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);

            data.StateAction = 2;
            _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(filePointer);
            Marshal.FreeHGlobal(pathPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public uint Size;
        public IntPtr Path;
        public IntPtr File;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll")]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
