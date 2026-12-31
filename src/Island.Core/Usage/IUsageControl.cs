namespace Island.Core.Usage;

/// <summary>A provider that reads an API with a key the user entered in Island.</summary>
public interface IKeyedUsageProvider : IUsageProvider
{
    /// <summary>Which key to create and what it needs to be allowed to do.</summary>
    string KeyHelp { get; }
    bool HasKey { get; }
    /// <summary>Stores a key, or removes it when null.</summary>
    void SetKey(string? key);
}

/// <summary>A provider whose data comes from local files.</summary>
public interface IFileUsageProvider : IUsageProvider
{
    IReadOnlyList<string> WatchFolders { get; }
}

/// <summary>A provider that receives readings from elsewhere, between fetches.</summary>
public interface IPushUsageProvider : IUsageProvider
{
    event Action<UsageSnapshot>? Pushed;
}

/// <summary>What the usage panel needs beyond reading. Implemented by <see cref="UsageService"/>.</summary>
public interface IUsageControl
{
    /// <summary>True while usage is on screen. Off screen, nothing is read between scheduled refreshes.</summary>
    bool IsForeground { get; set; }
    /// <summary>The provider's key settings, or null when it does not use a key.</summary>
    IKeyedUsageProvider? Keyed(string providerId);
    /// <summary>Stores or removes a key and refreshes. Throws <see cref="ArgumentException"/> for text that cannot be a key.</summary>
    Task SetKeyAsync(string providerId, string? key);
}
