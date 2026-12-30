namespace Island.Core.Activities;

/// <summary>Everything that can occupy the island.</summary>
public enum ActivityKind
{
    None, Media, FileShelf, Clipboard, Launcher, Agents, Usage, Approval, Notification, Settings, Home,
}

/// <summary>Higher wins. The order follows the attention rules in ARCHITECTURE.md.</summary>
public enum ActivityPriority
{
    Ambient = 0,        // music, routine agent activity
    Completion = 10,    // finished tasks
    UsageWarning = 20,
    Question = 30,      // an agent asks for clarification
    Failure = 40,       // failed or blocked agent
    Approval = 50,      // an agent cannot proceed without a decision
    UserInteraction = 100, // something the user opened, or is dragging, right now
}

/// <summary>How much room the island gives an activity.</summary>
public enum IslandSize { Dormant, Compact, Peek, Expanded }

/// <summary>One thing that wants the island's attention.</summary>
/// <param name="Id">Stable key. Posting the same id again updates the activity in place.</param>
/// <param name="Lifetime">Null means it stays until it is withdrawn.</param>
public sealed record Activity(
    string Id,
    ActivityKind Kind,
    ActivityPriority Priority,
    IslandSize PreferredSize,
    string Title,
    string? Detail = null,
    TimeSpan? Lifetime = null,
    object? Payload = null);

/// <summary>What the island should show now.</summary>
/// <param name="Primary">The activity in the main pill, or null when dormant.</param>
/// <param name="Satellites">Lower-priority ongoing activities shown as small indicators.</param>
/// <param name="IsUserSession">True while the user has a panel open. Background events never replace it.</param>
public sealed record IslandPresentation(
    Activity? Primary,
    IslandSize Size,
    IReadOnlyList<Activity> Satellites,
    bool IsUserSession)
{
    public static readonly IslandPresentation Dormant = new(null, IslandSize.Dormant, [], false);
}
