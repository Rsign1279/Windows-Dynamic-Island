using System.Security.Cryptography;
using Island.Windows.Clipboard;

namespace Island.Windows.Tests.Clipboard;

public class DpapiProtectorTests
{
    private readonly DpapiProtector _protector = new();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5_000_000)]
    public void Round_trip(int length)
    {
        var plaintext = RandomNumberGenerator.GetBytes(length);
        Assert.Equal(plaintext, _protector.Unprotect(_protector.Protect(plaintext)));
    }

    [Fact]
    public void Ciphertext_hides_the_content_and_rejects_changes()
    {
        var plaintext = "a readable marker in the text"u8;
        var cipher = _protector.Protect(plaintext);
        Assert.Equal(-1, cipher.AsSpan().IndexOf(plaintext));
        cipher[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => _protector.Unprotect(cipher));
        Assert.Throws<CryptographicException>(() => _protector.Unprotect([1, 2, 3]));
    }
}
