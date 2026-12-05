using AwesomeAssertions;
using Starling.Spec;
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

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#timer-initialisation-steps", "8.6")]
    public void A_timer_runs_with_the_clock_at_its_due_time_when_the_host_advances_past_it()
    {
        var loop = new WebEventLoop();
        var seen = new List<long>();

        loop.SetTimeout(() => seen.Add(loop.NowMilliseconds), 30);
        loop.SetTimeout(() => seen.Add(loop.NowMilliseconds), 70);
        loop.AdvanceBy(100);

        seen.Should().Equal(30, 70);
        loop.NowMilliseconds.Should().Be(100);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#timer-initialisation-steps", "8.6")]
    public void A_timer_that_rearms_itself_fires_once_per_period_within_one_advance()
    {
        var loop = new WebEventLoop();
        var seen = new List<long>();

        void Tick()
        {
            seen.Add(loop.NowMilliseconds);
            loop.SetTimeout(Tick, 10);
        }

        loop.SetTimeout(Tick, 10);
        loop.AdvanceBy(30);

        seen.Should().Equal(10, 20, 30);
    }

    [TestMethod]
    public void One_pass_runs_a_bounded_number_of_zero_delay_tasks()
    {
        var loop = new WebEventLoop();
        var runs = 0;

        void Again()
        {
            runs++;
            if (runs < 50_000)
            {
                loop.SetTimeout(Again, 0);
            }
        }

        loop.SetTimeout(Again, 0);
        loop.RunUntilIdle();

        runs.Should().BeLessThanOrEqualTo(10_000);
        loop.PendingTimerCount.Should().Be(1);
    }

    [TestMethod]
    public void Clearing_a_timer_that_already_ran_reports_false()
    {
        var loop = new WebEventLoop();
        var id = loop.SetTimeout(() => { }, 0);
        loop.RunUntilIdle();

        loop.ClearTimeout(id).Should().BeFalse();
        loop.PendingTimerCount.Should().Be(0);
    }

    [TestMethod]
    public void Set_then_clear_loops_keep_the_pending_count_at_the_live_timers()
    {
        var loop = new WebEventLoop();
        var fired = 0;
        loop.SetTimeout(() => fired++, 5);
        for (var i = 0; i < 5_000; i++)
        {
            loop.ClearTimeout(loop.SetTimeout(() => fired += 100, 1_000_000));
        }

        loop.PendingTimerCount.Should().Be(1);
        loop.AdvanceBy(2_000_000);
        fired.Should().Be(1);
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

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/timers-and-user-prompts.html#timer-initialisation-steps", "8.6")]
    public void A_clocked_loop_clamps_a_nested_zero_delay_chain_run_one_timer_at_a_time()
    {
        long now = 0;
        var loop = new WebEventLoop(() => now);
        var runs = 0;

        void Again()
        {
            runs++;
            loop.StartTimer(Again, 0);
        }

        loop.StartTimer(Again, 0);
        while (loop.RunNextDueTimer())
        {
        }

        runs.Should().Be(6);
        loop.NextTimerDueMilliseconds.Should().Be(4);

        now = 4;
        loop.RunNextDueTimer().Should().BeTrue();
        runs.Should().Be(7);
        loop.NextTimerDueMilliseconds.Should().Be(8);
    }

    [TestMethod]
    public void Discard_drops_every_pending_timer_frame_and_idle_callback()
    {
        var loop = new WebEventLoop();
        var ran = new List<string>();
        loop.SetTimeout(() => ran.Add("timer"), 0);
        loop.RequestAnimationFrame(_ => ran.Add("frame"));
        loop.RequestIdleCallback(_ => ran.Add("idle"), timeoutMilliseconds: null);

        loop.Discard();
        loop.AdvanceBy(100);

        ran.Should().BeEmpty();
        loop.PendingTimerCount.Should().Be(0);
    }
}
