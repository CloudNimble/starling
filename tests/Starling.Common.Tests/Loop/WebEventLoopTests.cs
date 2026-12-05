using AwesomeAssertions;
namespace Starling.Loop.Tests;

[TestClass]
public sealed class WebEventLoopTests
{
    [TestMethod]
    public void Microtasks_run_before_due_timers()
    {
        var loop = new WebEventLoop();
        var log = new List<string>();

        loop.SetTimeout(() => log.Add("timer"), 0);
        loop.QueueMicrotask(() => log.Add("microtask"));

        loop.RunUntilIdle();

        log.Should().Equal("microtask", "timer");
    }

    [TestMethod]
    public void Timers_wait_until_time_advances_and_can_be_cleared()
    {
        var loop = new WebEventLoop();
        var log = new List<string>();

        loop.SetTimeout(() => log.Add("late"), 10);
        var cancelled = loop.SetTimeout(() => log.Add("cancelled"), 5);
        loop.ClearTimeout(cancelled).Should().BeTrue();

        loop.AdvanceBy(5);
        log.Should().BeEmpty();

        loop.AdvanceBy(5);
        log.Should().Equal("late");
    }

    [TestMethod]
    public void A_host_driven_clock_runs_one_due_timer_per_turn()
    {
        long now = 100;
        var loop = new WebEventLoop(() => now);
        var log = new List<string>();
        void Again() { log.Add("again"); loop.SetTimeout(Again, 0); }

        var empty = loop.NextTimerDueMilliseconds;
        loop.SetTimeout(() => log.Add("later"), 20);
        loop.SetTimeout(Again, 0);
        var due = loop.NextTimerDueMilliseconds;
        var first = loop.RunNextDueTimer();
        var second = loop.RunNextDueTimer();
        now = 50;
        var clock = loop.NowMilliseconds;
        now = 120;
        while (log.Count < 5 && loop.RunNextDueTimer()) { }

        empty.Should().BeNull();
        due.Should().Be(100);
        (first, second).Should().Be((true, true));
        clock.Should().Be(100);
        log.Should().Equal("again", "again", "again", "later", "again");
    }
}
