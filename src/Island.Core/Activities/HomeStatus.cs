using Island.Core.Agents;
using Island.Core.Media;

namespace Island.Core.Activities;

/// <summary>One line about what is going on right now, for the home panel. Only states real services report.</summary>
/// <param name="Kind">What the line is about; None when nothing is going on.</param>
public sealed record HomeStatus(string Text, ActivityKind Kind, bool NeedsAttention)
{
    private const int MaxTitle = 60;

    public static HomeStatus From(MediaSnapshot? media, IReadOnlyList<AgentSession> sessions, int pendingApprovals, int shelfItems)
    {
        if (pendingApprovals > 0)
            return new(Count(pendingApprovals, "approval") + " waiting", ActivityKind.Agents, true);

        var stuck = sessions.Count(s => s.State is AgentState.WaitingForInput or AgentState.ApprovalRequired or AgentState.Blocked);
        if (stuck > 0)
            return new(Count(stuck, "agent") + " waiting for you", ActivityKind.Agents, true);

        var working = sessions.Count(s => IsWorking(s.State));
        if (working > 0)
            return new(Count(working, "agent") + " working", ActivityKind.Agents, false);

        if (media is { State: PlaybackState.Playing })
            return new("Playing " + Title(media), ActivityKind.Media, false);

        if (shelfItems > 0)
            return new(Count(shelfItems, "item") + " on the shelf", ActivityKind.FileShelf, false);

        return new("Nothing active", ActivityKind.None, false);
    }

    private static bool IsWorking(AgentState s) => s is AgentState.Initializing or AgentState.Thinking or AgentState.Executing
        or AgentState.RunningTools or AgentState.EditingFiles or AgentState.RunningTests;

    private static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    // Titles come from other apps: one line, bounded, and not cut through a surrogate pair.
    private static string Title(MediaSnapshot media)
    {
        var name = string.Join(' ', (media.Title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) return "in " + media.AppName;
        if (name.Length <= MaxTitle) return name;
        var end = char.IsHighSurrogate(name[MaxTitle - 1]) ? MaxTitle - 1 : MaxTitle;
        return name[..end].TrimEnd() + "…";
    }
}
