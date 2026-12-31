using System.Collections.Concurrent;
using Island.Windows.Shell;

namespace Island.Windows.Tests.Shell;

public class SingleInstanceTests
{
    /// <summary>A mutex belongs to a thread, so each "process" gets its own, which lives until the action returns.</summary>
    private static Thread Process(Action<SingleInstance> run)
    {
        var thread = new Thread(() => { using var instance = new SingleInstance(); run(instance); }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    [Fact]
    public void Several_launches_at_once_leave_exactly_one_running()
    {
        const int launches = 8;
        var first = new ConcurrentBag<bool>();
        using var start = new Barrier(launches);
        using var all = new CountdownEvent(launches);
        var threads = Enumerable.Range(0, launches).Select(_ => new Thread(() =>
        {
            start.SignalAndWait();
            using var instance = new SingleInstance();
            first.Add(instance.IsFirst);
            all.Signal();
            all.Wait(TimeSpan.FromSeconds(10));
        }) { IsBackground = true }).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) Assert.True(t.Join(TimeSpan.FromSeconds(20)));
        Assert.Equal(launches, first.Count);
        Assert.Single(first, f => f);
    }

    [Fact]
    public void A_second_launch_reaches_an_instance_that_is_still_starting()
    {
        using var second = new ManualResetEventSlim();
        using var opened = new ManualResetEventSlim();
        using var running = new ManualResetEventSlim();
        var isFirst = false;
        var first = Process(instance =>
        {
            isFirst = instance.IsFirst;
            running.Set();
            second.Wait(TimeSpan.FromSeconds(10)); // services are being built; nobody listens yet
            instance.Listen(opened.Set, () => { });
            opened.Wait(TimeSpan.FromSeconds(10));
        });
        Assert.True(running.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(Process(instance => instance.SignalOpen()).Join(TimeSpan.FromSeconds(10)));
        second.Set();
        Assert.True(first.Join(TimeSpan.FromSeconds(20)));
        Assert.Equal((true, true), (isFirst, opened.IsSet));
    }

    [Fact]
    public void Quit_waits_for_the_running_instance_and_gives_up_on_one_that_hangs()
    {
        using var running = new ManualResetEventSlim();
        using var quit = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var first = Process(instance =>
        {
            instance.Listen(() => { }, quit.Set);
            running.Set();
            leave.Wait(TimeSpan.FromSeconds(20));
        });
        Assert.True(running.Wait(TimeSpan.FromSeconds(10)));
        bool? hanging = null, gone = null;
        Assert.True(Process(instance =>
        {
            hanging = instance.RequestQuit(TimeSpan.FromMilliseconds(300));
            leave.Set();
            gone = instance.RequestQuit(TimeSpan.FromSeconds(10));
        }).Join(TimeSpan.FromSeconds(20)));
        Assert.True(quit.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal((false, true), (hanging, gone));
        Assert.True(first.Join(TimeSpan.FromSeconds(10)));
    }
}
