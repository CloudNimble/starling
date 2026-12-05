// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;

namespace Starling.Headless.Tests;

[TestClass]
public sealed class ProgramStatusTests
{
    [TestMethod]
    public void Working_reports_the_render_target()
    {
        ProgramStatus.Working("Rendering https://example.com").Should().Be(
            "\e]7501;state=working:app=starling:msg=UmVuZGVyaW5nIGh0dHBzOi8vZXhhbXBsZS5jb20=\e\\");
    }

    [TestMethod]
    public void Done_reports_the_result()
    {
        ProgramStatus.Done("Rendered example.png (800x600)").Should().Be(
            "\e]7501;state=done:app=starling:msg=UmVuZGVyZWQgZXhhbXBsZS5wbmcgKDgwMHg2MDAp\e\\");
    }

    [TestMethod]
    public void Error_reports_the_failure()
    {
        ProgramStatus.Error("Name resolution failed for nope.invalid").Should().Be(
            "\e]7501;state=error:app=starling:msg=TmFtZSByZXNvbHV0aW9uIGZhaWxlZCBmb3Igbm9wZS5pbnZhbGlk\e\\");
    }

    [TestMethod]
    public void Control_characters_in_the_message_become_spaces()
    {
        ProgramStatus.Error("line one\nline two").Should().Be(
            "\e]7501;state=error:app=starling:msg=bGluZSBvbmUgbGluZSB0d28=\e\\");
    }

    [TestMethod]
    public void Long_messages_are_cut_to_2048_bytes_without_splitting_a_character()
    {
        var message = new string('a', 2047) + "é";

        var expected = string.Concat(Enumerable.Repeat("YWFh", 682)) + "YQ==";
        ProgramStatus.Error(message).Should().Be($"\e]7501;state=error:app=starling:msg={expected}\e\\");
    }

    [TestMethod]
    public void Idle_and_clear_carry_no_message()
    {
        ProgramStatus.Idle.Should().Be("\e]7501;state=idle:app=starling\e\\");
        ProgramStatus.Clear.Should().Be("\e]7501;state=clear\e\\");
    }
}
