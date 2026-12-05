// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Dom.Tests;

[TestClass]
public sealed class PointerEventTests
{
    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#converting-between-tiltx-tilty-and-altitudeangle-azimuthangle")]
    public void Orientation_converts_tilt_to_spherical_angles()
    {
        var orientation = PointerOrientation.From(0, 45, null, null);

        orientation.TiltY.Should().Be(45);
        orientation.AltitudeAngle.Should().BeApproximately(Math.PI / 4, 1e-9);
        orientation.AzimuthAngle.Should().BeApproximately(Math.PI / 2, 1e-9);
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#converting-between-tiltx-tilty-and-altitudeangle-azimuthangle")]
    public void Orientation_converts_spherical_angles_to_rounded_tilt()
    {
        var orientation = PointerOrientation.From(null, null, Math.PI / 4, Math.PI);

        orientation.TiltX.Should().Be(-45);
        orientation.TiltY.Should().Be(0);
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#converting-between-tiltx-tilty-and-altitudeangle-azimuthangle")]
    public void Orientation_keeps_given_angles_when_tilt_is_also_given()
    {
        var orientation = PointerOrientation.From(10, null, 1.0, 2.0);

        orientation.Should().Be(new PointerOrientation(10, 0, 1.0, 2.0));
        PointerOrientation.From(null, null, null, null).Should().Be(PointerOrientation.Default);
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#process-pending-pointer-capture")]
    public void Capture_takes_effect_at_processing_and_moves_to_the_document_when_the_target_leaves()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var div = doc.CreateElement("div");
        doc.AppendChild(html);
        html.AppendChild(div);
        doc.PointerCapture.SetButtonsActive(true);

        div.SetPointerCapture(PointerEvent.MousePointerId);
        var hasBefore = div.HasPointerCapture(PointerEvent.MousePointerId);
        var targetBefore = doc.PointerCapture.CaptureTarget;
        var got = doc.PointerCapture.ProcessPending(doc);
        html.RemoveChild(div);
        var lost = doc.PointerCapture.ProcessPending(doc);

        hasBefore.Should().BeTrue();
        targetBefore.Should().BeNull();
        got.Should().Equal((div, "gotpointercapture"));
        lost.Should().Equal((doc, "lostpointercapture"));
        doc.PointerCapture.CaptureTarget.Should().BeNull();
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#dom-element-setpointercapture")]
    public void Capture_is_ignored_while_no_button_is_held()
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);

        div.SetPointerCapture(PointerEvent.MousePointerId);

        div.HasPointerCapture(PointerEvent.MousePointerId).Should().BeFalse();
        doc.PointerCapture.ProcessPending(doc).Should().BeEmpty();
    }
}
