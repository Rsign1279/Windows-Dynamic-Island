namespace Island.App.Views;

/// <summary>A view that shows the state of a drag over the island.</summary>
public interface IDropTarget
{
    /// <param name="count">How many items are being dragged; 1 until the source has told.</param>
    void SetDropState(bool dragging, int count);
}
