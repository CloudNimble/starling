// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Net.ServerSentEvents;
using Starling.Spec;

namespace Starling.Net.Tests.ServerSentEvents;

[TestClass]
public sealed class EventStreamParserTests
{
    private const string ParsingUrl = "https://html.spec.whatwg.org/multipage/server-sent-events.html#parsing-an-event-stream";
    private const string ParsingSection = "9.2.5 Parsing an event stream";
    private const string InterpretingUrl = "https://html.spec.whatwg.org/multipage/server-sent-events.html#event-stream-interpretation";
    private const string InterpretingSection = "9.2.6 Interpreting an event stream";

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Data_lines_join_with_line_feeds_into_one_message()
    {
        var items = Parse("data: YHOO\ndata: +2\ndata: 10\n\n");

        items.Should().Equal(new EventStreamItem.Message("message", "YHOO\n+2\n10", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Comments_are_ignored_and_id_sets_or_resets_the_last_event_id()
    {
        var items = Parse(": test stream\n\ndata: first event\nid: 1\n\ndata:second event\nid\n\ndata:  third event\n\n");

        items.Should().Equal(
            new EventStreamItem.Message("message", "first event", "1"),
            new EventStreamItem.Message("message", "second event", ""),
            new EventStreamItem.Message("message", " third event", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Empty_data_dispatches_and_a_block_without_a_blank_line_is_discarded()
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        parser.Feed(Encoding.UTF8.GetBytes("data\n\ndata\ndata\n\ndata:"), items);
        parser.EndOfStream();

        items.Should().Equal(
            new EventStreamItem.Message("message", "", ""),
            new EventStreamItem.Message("message", "\n", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void One_space_after_the_colon_is_removed()
    {
        var items = Parse("data:test\n\ndata: test\n\n");

        items.Should().Equal(
            new EventStreamItem.Message("message", "test", ""),
            new EventStreamItem.Message("message", "test", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Event_field_names_the_event_for_one_dispatch_only()
    {
        var items = Parse("event: add\ndata: 73857293\n\ndata: plain\n\nevent: remove\n\n");

        items.Should().Equal(
            new EventStreamItem.Message("add", "73857293", ""),
            new EventStreamItem.Message("message", "plain", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Last_event_id_persists_across_events_until_changed()
    {
        var items = Parse("id: 7\ndata: a\n\ndata: b\n\nid: 8\n\ndata: c\n\n");

        items.Should().Equal(
            new EventStreamItem.Message("message", "a", "7"),
            new EventStreamItem.Message("message", "b", "7"),
            new EventStreamItem.Message("message", "c", "8"));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Id_containing_null_is_ignored()
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        parser.Feed(Encoding.UTF8.GetBytes("id: good\n\nid: b\0d\ndata: x\n\n"), items);

        items.Should().Equal(new EventStreamItem.Message("message", "x", "good"));
        parser.LastEventId.Should().Be("good");
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Retry_accepts_only_ascii_digits()
    {
        var items = Parse("retry: 1500\nretry: 15s\nretry: -1\nretry:\nretry: 2 0\nretry: 0\n");

        items.Should().Equal(new EventStreamItem.Retry(1500), new EventStreamItem.Retry(0));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void Unknown_fields_and_a_field_without_colon_are_handled()
    {
        var items = Parse("foo: bar\ndata\ndata: x\n\n");

        items.Should().Equal(new EventStreamItem.Message("message", "\nx", ""));
    }

    [SpecFact]
    [Spec("html", ParsingUrl, ParsingSection)]
    public void Cr_lf_and_crlf_each_end_a_line()
    {
        var items = Parse("data: a\rdata: b\ndata: c\r\n\r\ndata: d\r\rdata: e\n\n");

        items.Should().Equal(
            new EventStreamItem.Message("message", "a\nb\nc", ""),
            new EventStreamItem.Message("message", "d", ""),
            new EventStreamItem.Message("message", "e", ""));
    }

    [SpecFact]
    [Spec("html", ParsingUrl, ParsingSection)]
    public void One_leading_bom_is_ignored()
    {
        var items = Parse("﻿data: first\n\n");
        var twice = Parse("﻿﻿data: second\n\ndata: third\n\n");

        items.Should().Equal(new EventStreamItem.Message("message", "first", ""));
        twice.Should().Equal(new EventStreamItem.Message("message", "third", ""));
    }

    [SpecFact]
    [Spec("html", ParsingUrl, ParsingSection)]
    public void Byte_at_a_time_feeding_matches_one_chunk()
    {
        const string stream = "﻿event: café\r\ndata: 日本 \U0001F600\r\nid: ü\r\n\r\ndata: x\r\r";
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        foreach (var b in Encoding.UTF8.GetBytes(stream))
        {
            parser.Feed([b], items);
        }

        items.Should().Equal(Parse(stream));
        items.Should().Equal(
            new EventStreamItem.Message("café", "日本 \U0001F600", "ü"),
            new EventStreamItem.Message("message", "x", "ü"));
    }

    [SpecFact]
    [Spec("html", ParsingUrl, ParsingSection)]
    public void Cr_at_chunk_end_and_lf_at_next_chunk_start_are_one_line_ending()
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        parser.Feed("data: a\r"u8, items);
        parser.Feed("\ndata: b\r"u8, items);
        parser.Feed("\n\r"u8, items);
        parser.Feed("\n"u8, items);

        items.Should().Equal(new EventStreamItem.Message("message", "a\nb", ""));
    }

    [SpecFact]
    [Spec("html", ParsingUrl, ParsingSection)]
    public void Invalid_utf8_decodes_to_replacement_characters()
    {
        var items = Parse([.. "data: a"u8, 0xFF, .. "b\n\n"u8]);

        items.Should().Equal(new EventStreamItem.Message("message", "a�b", ""));
    }

    [SpecFact]
    [Spec("html", InterpretingUrl, InterpretingSection)]
    public void End_of_stream_discards_the_pending_event_but_keeps_the_last_event_id()
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        parser.Feed("id: 5\ndata: a\n\nevent: x\ndata: lost\nid: 6\n"u8, items);
        parser.EndOfStream();
        parser.Feed("﻿data: next\n\n"u8.ToArray(), items);

        items.Should().Equal(
            new EventStreamItem.Message("message", "a", "5"),
            new EventStreamItem.Message("message", "next", "5"));
        parser.LastEventId.Should().Be("5");
    }

    private static List<EventStreamItem> Parse(string stream) => Parse(Encoding.UTF8.GetBytes(stream));

    private static List<EventStreamItem> Parse(byte[] stream)
    {
        var parser = new EventStreamParser();
        var items = new List<EventStreamItem>();
        parser.Feed(stream, items);
        return items;
    }
}
