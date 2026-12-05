// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Starling.Common.Image;

namespace Starling.Common.Tests;

[TestClass]
public sealed class PixelBudgetTests
{
    [TestMethod]
    public void A_released_lease_that_is_still_referenced_does_not_keep_its_pixels()
    {
        var pixels = new PixelBudget(1 << 20);
        var (lease, weak) = LeaseAndRelease(pixels);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        weak.TryGetTarget(out _).Should().BeFalse();
        lease.IsReleased.Should().BeTrue();
        pixels.UsedBytes.Should().Be(0);
    }

    [TestMethod]
    public void Shared_pixels_are_charged_once_until_the_last_holder_lets_go()
    {
        var pixels = new PixelBudget(1000);
        var scope = new PixelScope(pixels);
        var buffer = new byte[600];

        var first = scope.TryLease(buffer, 600);
        var second = scope.TryLease(buffer, 600);
        var other = scope.TryLease(new byte[600], 600);
        first!.Release();
        var usedWhileShared = pixels.UsedBytes;
        second!.Release();

        other.Should().BeNull();
        usedWhileShared.Should().Be(600);
        pixels.UsedBytes.Should().Be(0);
    }

    [TestMethod]
    public void Moving_a_lease_charges_the_new_pixels_and_returns_the_rest()
    {
        var pixels = new PixelBudget(1000);
        var scope = new PixelScope(pixels);
        var surface = scope.TryLease(800, static () => new byte[800]);

        var moved = surface!.MoveTo(new byte[400], 400);

        surface.IsReleased.Should().BeTrue();
        pixels.UsedBytes.Should().Be(400);
        moved!.Release();
        pixels.UsedBytes.Should().Be(0);
    }

    [TestMethod]
    public void Ending_a_scope_releases_its_leases_passes_script_memory_to_the_parent_and_refuses_new_ones()
    {
        var pixels = new PixelBudget(1000);
        var page = new PixelScope(pixels);
        var frame = page.CreateChild();
        var bitmap = frame.TryLease(100, static () => new byte[100]);
        var data = frame.TryLease(200, static () => new byte[200], PixelTeardown.PassToParent);

        frame.End();
        var afterFrame = pixels.UsedBytes;
        var refused = frame.TryLease(1, static () => new byte[1]);
        page.End();

        bitmap!.Pixels.Should().BeNull();
        afterFrame.Should().Be(200);
        refused.Should().BeNull();
        data!.IsReleased.Should().BeTrue();
        pixels.UsedBytes.Should().Be(0);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (PixelLease Lease, WeakReference<byte[]> Pixels) LeaseAndRelease(PixelBudget pixels)
    {
        var buffer = new byte[1024];
        var lease = new PixelScope(pixels).TryLease(buffer, buffer.Length)!;
        lease.Release();
        return (lease, new WeakReference<byte[]>(buffer));
    }
}
