namespace Island.Core.Usage;

/// <summary>Secrets the user gave to Island. Implementations must never log a value.</summary>
public interface ICredentialStore
{
    string? Read(string name);
    /// <summary>Creates or replaces. Throws when the store refuses, so the user can be told.</summary>
    void Write(string name, string secret);
    /// <summary>Does nothing when there is no such credential.</summary>
    void Delete(string name);
}
