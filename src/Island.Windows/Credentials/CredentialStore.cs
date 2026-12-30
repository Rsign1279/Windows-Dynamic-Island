using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Island.Core.Platform;
using Island.Core.Usage;

namespace Island.Windows.Credentials;

/// <summary>
/// Keeps secrets in Windows Credential Manager as generic credentials of the current user on this PC. Windows encrypts
/// them at rest; like any generic credential, other programs running as the same user can read them.
/// </summary>
public sealed unsafe partial class CredentialStore(ILog log, string prefix = "ISLAND/") : ICredentialStore
{
    private const uint Generic = 1;              // CRED_TYPE_GENERIC
    private const uint PersistLocalMachine = 2;  // CRED_PERSIST_LOCAL_MACHINE: survives sign-out, does not roam
    private const int MaxBlob = 5 * 512;         // CRED_MAX_CREDENTIAL_BLOB_SIZE
    private const int NotFound = 1168;           // ERROR_NOT_FOUND

    public string? Read(string name)
    {
        if (!CredReadW(prefix + name, Generic, 0, out var credential))
        {
            int error = Marshal.GetLastPInvokeError();
            if (error != NotFound) log.Error("credentials", $"Read failed with error {error}");
            return null;
        }
        var blob = new Span<byte>(credential->CredentialBlob, (int)credential->CredentialBlobSize);
        try { return Encoding.UTF8.GetString(blob); }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            CredFree(credential);
        }
    }

    public void Write(string name, string secret)
    {
        var blob = Encoding.UTF8.GetBytes(secret);
        try
        {
            if (blob.Length is 0 or > MaxBlob) throw new ArgumentException("The secret is empty or too long.", nameof(secret));
            fixed (char* target = prefix + name, user = Environment.UserName)
            fixed (byte* data = blob)
            {
                var credential = new Credential
                {
                    Type = Generic, TargetName = target, UserName = user, Persist = PersistLocalMachine,
                    CredentialBlob = data, CredentialBlobSize = (uint)blob.Length,
                };
                if (!CredWriteW(&credential, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally { CryptographicOperations.ZeroMemory(blob); }
    }

    public void Delete(string name)
    {
        if (CredDeleteW(prefix + name, Generic, 0)) return;
        int error = Marshal.GetLastPInvokeError();
        if (error != NotFound) throw new Win32Exception(error);
    }

    /// <summary>CREDENTIALW from wincred.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public char* TargetName;
        public char* Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public byte* CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public void* Attributes;
        public char* TargetAlias;
        public char* UserName;
    }

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredReadW(string target, uint type, uint flags, out Credential* credential);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWriteW(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDeleteW(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void CredFree(void* buffer);
}
