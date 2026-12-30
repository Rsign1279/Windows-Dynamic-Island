namespace Island.Core.Agents;

/// <summary>
/// The rules for deciding on a request, kept apart from the view so that they can be tested. Not thread-safe.
/// A new request never takes the place of the one under review, and Allow opens only after the user could read all of it.
/// </summary>
public sealed class ApprovalReview(TimeProvider time)
{
    /// <summary>Longer than a double click, or a click meant for something that just moved away.</summary>
    public static readonly TimeSpan Guard = TimeSpan.FromMilliseconds(600);

    private DateTimeOffset? _readSince;

    /// <summary>The request on display. Stays while it is under review, even when it is gone; see <see cref="IsGone"/>.</summary>
    public ApprovalRequest? Current { get; private set; }
    public bool IsReviewing { get; private set; }
    /// <summary>The request under review was answered in the agent, or has expired.</summary>
    public bool IsGone { get; private set; }
    public int PendingCount { get; private set; }

    public void Update(IReadOnlyList<ApprovalRequest> pending)
    {
        PendingCount = pending.Count;
        var same = Current is null ? null : pending.FirstOrDefault(r => r.Id == Current.Id);
        if (IsReviewing) IsGone = same is null;
        else Current = same ?? pending.FirstOrDefault();
    }

    /// <summary>Shows a particular request, unless another one is under review.</summary>
    public void Select(ApprovalRequest request)
    {
        if (!IsReviewing) Current = request;
    }

    public void BeginReview()
    {
        if (Current is null || IsReviewing) return;
        (IsReviewing, IsGone, _readSince) = (true, false, null);
    }

    /// <summary>The end of the details is on screen.</summary>
    public void MarkRead()
    {
        if (IsReviewing) _readSince ??= time.GetUtcNow();
    }

    public bool CanDeny => IsReviewing && !IsGone && Current!.SupportsDirectDecision && time.GetUtcNow() < Current.ExpiresAt;

    public bool CanAllow => CanDeny && time.GetUtcNow() - _readSince >= Guard;

    /// <summary>Ends the review and moves on to the next request, if any.</summary>
    public void EndReview(IReadOnlyList<ApprovalRequest> pending)
    {
        (IsReviewing, IsGone, _readSince, Current) = (false, false, null, null);
        Update(pending);
    }
}
