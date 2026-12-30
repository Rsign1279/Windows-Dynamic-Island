using Island.Core.Platform;
using Island.Windows.Credentials;

namespace Island.Windows.Tests.Credentials;

public sealed class CredentialStoreTests : IDisposable
{
    // A unique prefix keeps the tests away from the real credentials of whoever runs them.
    private readonly CredentialStore _store = new(NullLog.Instance, $"ISLAND-test-{Guid.NewGuid():N}/");

    public void Dispose() => _store.Delete("key");

    [Fact]
    public void Round_trips_and_replaces()
    {
        Assert.Null(_store.Read("key"));
        _store.Write("key", "first-é-值");
        Assert.Equal("first-é-值", _store.Read("key"));
        _store.Write("key", "second");
        Assert.Equal("second", _store.Read("key"));
    }

    [Fact]
    public void Deleting_removes_it_and_is_repeatable()
    {
        _store.Write("key", "secret");
        _store.Delete("key");
        _store.Delete("key");
        Assert.Null(_store.Read("key"));
    }

    [Fact]
    public void Another_instance_sees_the_same_credential_only_with_the_same_name()
    {
        _store.Write("key", "secret");
        Assert.Null(_store.Read("other"));
        Assert.Null(new CredentialStore(NullLog.Instance, $"ISLAND-test-{Guid.NewGuid():N}/").Read("key"));
    }

    [Theory]
    [InlineData(2560, true)]
    [InlineData(2561, false)]
    public void Accepts_secrets_up_to_the_windows_limit(int length, bool fits)
    {
        var secret = new string('k', length);
        if (fits)
        {
            _store.Write("key", secret);
            Assert.Equal(secret, _store.Read("key"));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => _store.Write("key", secret));
            Assert.Null(_store.Read("key"));
        }
    }

    [Fact]
    public void Refuses_an_empty_secret() => Assert.Throws<ArgumentException>(() => _store.Write("key", ""));
}
