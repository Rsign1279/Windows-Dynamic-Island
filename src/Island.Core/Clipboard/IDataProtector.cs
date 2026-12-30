namespace Island.Core.Clipboard;

/// <summary>Encrypts data at rest for the current user. Implementations throw rather than return plaintext.</summary>
public interface IDataProtector
{
    byte[] Protect(ReadOnlySpan<byte> plaintext);
    /// <summary>Throws <see cref="System.Security.Cryptography.CryptographicException"/> when the data cannot be decrypted.</summary>
    byte[] Unprotect(ReadOnlySpan<byte> ciphertext);
}
