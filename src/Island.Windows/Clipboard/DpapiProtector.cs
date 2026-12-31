using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Island.Core.Clipboard;

namespace Island.Windows.Clipboard;

/// <summary>
/// DPAPI for the current Windows user. Protects the file against other accounts and against a copied disk; it does not
/// protect against software already running as the same user.
/// </summary>
public sealed unsafe partial class DpapiProtector : IDataProtector
{
    private const uint UiForbidden = 1;

    /// <summary>Binds the data to its purpose, so a blob from elsewhere is not accepted as ours. Not a secret.</summary>
    private static ReadOnlySpan<byte> Purpose => "Island.Clipboard.v1"u8;

    public byte[] Protect(ReadOnlySpan<byte> plaintext) => Transform(plaintext, protect: true);
    public byte[] Unprotect(ReadOnlySpan<byte> ciphertext) => Transform(ciphertext, protect: false);

    private static byte[] Transform(ReadOnlySpan<byte> input, bool protect)
    {
        byte nothing = 0;
        fixed (byte* data = input, purpose = Purpose)
        {
            // An empty span has no address, and DPAPI refuses a null pointer even for zero bytes.
            Blob source = new() { Size = (uint)input.Length, Data = data is null ? &nothing : data }, entropy = new() { Size = (uint)Purpose.Length, Data = purpose }, result = default;
            var ok = protect
                ? CryptProtectData(&source, null, &entropy, 0, 0, UiForbidden, &result)
                : CryptUnprotectData(&source, 0, &entropy, 0, 0, UiForbidden, &result);
            if (!ok) throw new CryptographicException(Marshal.GetHRForLastWin32Error());
            try
            {
                return new ReadOnlySpan<byte>(result.Data, (int)result.Size).ToArray();
            }
            finally
            {
                new Span<byte>(result.Data, (int)result.Size).Clear();
                LocalFree((nint)result.Data);
            }
        }
    }

    private struct Blob
    {
        public uint Size;
        public byte* Data;
    }

    [LibraryImport("crypt32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(Blob* input, string? description, Blob* entropy, nint reserved, nint prompt, uint flags, Blob* output);

    [LibraryImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(Blob* input, nint description, Blob* entropy, nint reserved, nint prompt, uint flags, Blob* output);

    [LibraryImport("kernel32")]
    private static partial nint LocalFree(nint memory);
}
