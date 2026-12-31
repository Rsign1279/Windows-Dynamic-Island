using System.Security.Cryptography;
using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Storage;

namespace Island.Core.Tests;

/// <summary>A database in its own folder, removed afterwards.</summary>
internal sealed class TempDatabase : IDisposable
{
    public AppPaths Paths { get; } = new(Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N")));
    public IslandDatabase Database { get; private set; }
    public TempDatabase() => Database = new(Paths, NullLog.Instance);
    public void Reopen()
    {
        Database.Dispose();
        Database = new(Paths, NullLog.Instance);
    }
    public void Dispose()
    {
        Database.Dispose();
        // Work that was under way may hold the file a moment longer. One that never lets go is a leak and fails the test.
        for (var i = 0; Directory.Exists(Paths.Root); i++)
        {
            try { Directory.Delete(Paths.Root, true); }
            catch (IOException) when (i < 40) { Thread.Sleep(50); }
        }
    }
}

/// <summary>AES-GCM, so ciphertext differs every time and tampering or a wrong key throws, as with DPAPI.</summary>
internal sealed class TestProtector : IDataProtector
{
    public byte[] Key { get; set; } = RandomNumberGenerator.GetBytes(32);
    public byte[] Protect(ReadOnlySpan<byte> plaintext)
    {
        var output = new byte[28 + plaintext.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, 12));
        using var aes = new AesGcm(Key, 16);
        aes.Encrypt(output.AsSpan(0, 12), plaintext, output.AsSpan(28), output.AsSpan(12, 16));
        return output;
    }
    public byte[] Unprotect(ReadOnlySpan<byte> ciphertext)
    {
        var output = new byte[ciphertext.Length - 28];
        using var aes = new AesGcm(Key, 16);
        aes.Decrypt(ciphertext[..12], ciphertext[28..], ciphertext[12..28], output);
        return output;
    }
}

internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class TestSettings(IslandSettings? initial = null) : ISettingsService
{
    public IslandSettings Current { get; private set; } = initial ?? new();
    public event Action<IslandSettings, IslandSettings>? Changed;
    public void Update(Func<IslandSettings, IslandSettings> change)
    {
        var before = Current;
        Current = change(before);
        Changed?.Invoke(before, Current);
    }
}

internal static class Eventually
{
    public static async Task True(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
