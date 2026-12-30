using System.Runtime.InteropServices;
using Island.Core.Motion;
using Windows.UI.Composition;

namespace Island.Windows.Tests.Motion;

/// <summary>
/// The system compositor speaks the same expression language as the one in the Windows App SDK and rejects a malformed
/// expression in StartAnimation. This checks that Windows accepts what Island.Core generates; the curve is checked there.
/// </summary>
public partial class SpringExpressionTests
{
    [Theory, InlineData(0.76), InlineData(1), InlineData(1.5)]
    public void Windows_accepts_the_spring_expression(double ratio)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Start(new Spring(15, ratio)); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private static void Start(Spring spring)
    {
        // A compositor needs a DispatcherQueue on its thread: DQTYPE_THREAD_CURRENT, DQTAT_COM_STA.
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new Options { Size = 12, ThreadType = 2, Apartment = 2 }, out _));
        using var compositor = new Compositor();
        using var set = compositor.CreatePropertySet();
        set.InsertScalar("width", 180);
        set.InsertScalar("widthTime", 0);

        var track = SpringTrack.AtRest(180).Retarget(TimeSpan.Zero, 400, spring);
        using var value = compositor.CreateExpressionAnimation(SpringExpression.Build(spring, "s.widthTime"));
        value.SetReferenceParameter("s", set);
        foreach (var (name, number) in SpringExpression.Parameters(track, 0.5)) value.SetScalarParameter(name, number);
        set.StartAnimation("width", value);

        using var malformed = compositor.CreateExpressionAnimation("s.width +* 2");
        malformed.SetReferenceParameter("s", set);
        Assert.ThrowsAny<Exception>(() => set.StartAnimation("widthTime", malformed));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public int Size, ThreadType, Apartment;
    }

    [LibraryImport("CoreMessaging.dll")]
    private static partial int CreateDispatcherQueueController(Options options, out nint controller);
}
