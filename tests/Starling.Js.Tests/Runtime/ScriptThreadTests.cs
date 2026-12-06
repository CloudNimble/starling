// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Runtime;

namespace Starling.Js.Tests.Runtime;

/// <summary>One thread at a time runs script on an event loop. The thread may
/// change between calls, but a second thread cannot enter while one is inside.</summary>
[TestClass]
public sealed class ScriptThreadTests
{
    [TestMethod]
    public async Task A_second_thread_cannot_enter_while_another_is_inside()
    {
        var runtime = new JsRuntime();
        using var inside = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var first = Task.Run(() => runtime.WithActiveVm(() =>
        {
            inside.Set();
            leave.Wait();
        }));
        inside.Wait();

        Func<Task> second = () => Task.Run(() => runtime.WithActiveVm(static () => { }));

        await second.Should().ThrowAsync<InvalidOperationException>();
        leave.Set();
        await first;
    }

    [TestMethod]
    public async Task Another_thread_can_enter_once_the_first_has_left()
    {
        var runtime = new JsRuntime();
        runtime.WithActiveVm(() => runtime.SetGlobal("x", JsValue.Number(1)));

        var read = await Task.Run(() =>
        {
            var value = JsValue.Undefined;
            runtime.WithActiveVm(() => value = runtime.GetGlobal("x"));
            return value;
        });

        read.AsNumber.Should().Be(1);
    }

    [TestMethod]
    public async Task Runtimes_that_share_an_event_loop_admit_one_thread()
    {
        var page = new JsRuntime();
        var frame = new JsRuntime();
        frame.JoinEventLoop(page);
        using var inside = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        var first = Task.Run(() => page.WithActiveVm(() =>
        {
            inside.Set();
            leave.Wait();
        }));
        inside.Wait();

        Func<Task> second = () => Task.Run(() => frame.WithActiveVm(static () => { }));

        await second.Should().ThrowAsync<InvalidOperationException>();
        leave.Set();
        await first;
    }

    [TestMethod]
    public void A_nested_entry_on_the_same_thread_is_allowed()
    {
        var runtime = new JsRuntime();
        var ran = false;

        runtime.WithActiveVm(() => runtime.WithActiveVm(() => ran = true));

        ran.Should().BeTrue();
    }

    [TestMethod]
    public void A_dedicated_thread_runs_script_in_place_of_the_waiting_thread()
    {
        var runtime = new JsRuntime();
        var caller = Environment.CurrentManagedThreadId;
        var helper = 0;

        runtime.WithActiveVm(() => helper = runtime.RunOnDedicatedThread(() =>
        {
            runtime.WithActiveVm(() => runtime.SetGlobal("y", JsValue.Number(2)));
            return Environment.CurrentManagedThreadId;
        }, 1024 * 1024, "test"));

        helper.Should().NotBe(caller);
        runtime.GetGlobal("y").AsNumber.Should().Be(2);
        runtime.WithActiveVm(static () => { });
    }
}
