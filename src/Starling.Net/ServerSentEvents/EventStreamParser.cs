// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Net.ServerSentEvents;

/// <summary>One result of interpreting an event stream.</summary>
public abstract record EventStreamItem
{
    private EventStreamItem()
    {
    }

    /// <summary>An event to dispatch. <paramref name="Type"/> is <c>message</c>
    /// when the stream named no type.</summary>
    public sealed record Message(string Type, string Data, string LastEventId) : EventStreamItem;

    /// <summary>A <c>retry</c> field set the reconnection time.</summary>
    public sealed record Retry(long Milliseconds) : EventStreamItem;
}

/// <summary>
/// The event stream parser and interpreter of the HTML Standard
/// (§9.2.5 "Parsing an event stream" and §9.2.6 "Interpreting an event
/// stream"). Feed it the body bytes in any chunking. One parser serves one
/// <c>EventSource</c> across reconnections, because the last event ID persists.
/// </summary>
public sealed class EventStreamParser
{
    private readonly Decoder _decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false).GetDecoder();
    private readonly StringBuilder _line = new();
    private readonly StringBuilder _data = new();
    private string _eventType = "";
    private string _lastEventIdBuffer = "";
    private bool _atStreamStart = true;
    private bool _afterCr;
    private char[] _chars = new char[256];

    /// <summary>The event source's last event ID string, sent as <c>Last-Event-ID</c> on reconnection.</summary>
    public string LastEventId { get; private set; } = "";

    /// <summary>Decodes <paramref name="bytes"/> as UTF-8 and appends any
    /// events and retry changes they complete to <paramref name="output"/>.</summary>
    public void Feed(ReadOnlySpan<byte> bytes, List<EventStreamItem> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var needed = _decoder.GetCharCount(bytes, flush: false);
        if (needed > _chars.Length)
        {
            _chars = new char[Math.Max(needed, _chars.Length * 2)];
        }

        var count = _decoder.GetChars(bytes, _chars, flush: false);
        Consume(_chars.AsSpan(0, count), output);
    }

    /// <summary>Ends the current response. The standard discards an event that
    /// the stream ended before its blank line, so nothing is emitted, and an
    /// <c>id</c> of that event does not change <see cref="LastEventId"/>. The
    /// next <see cref="Feed"/> starts a new stream, which may begin with a BOM.</summary>
    public void EndOfStream()
    {
        _decoder.Reset();
        _line.Clear();
        _data.Clear();
        _eventType = "";
        _lastEventIdBuffer = LastEventId;
        _atStreamStart = true;
        _afterCr = false;
    }

    private void Consume(ReadOnlySpan<char> chars, List<EventStreamItem> output)
    {
        foreach (var c in chars)
        {
            if (_atStreamStart)
            {
                _atStreamStart = false;
                if (c == '﻿')
                {
                    continue;
                }
            }

            if (_afterCr)
            {
                _afterCr = false;
                if (c == '\n')
                {
                    continue;
                }
            }

            switch (c)
            {
                case '\r':
                    _afterCr = true;
                    ProcessLine(output);
                    break;
                case '\n':
                    ProcessLine(output);
                    break;
                default:
                    _line.Append(c);
                    break;
            }
        }
    }

    private void ProcessLine(List<EventStreamItem> output)
    {
        var line = _line.ToString();
        _line.Clear();
        if (line.Length == 0)
        {
            Dispatch(output);
            return;
        }

        if (line[0] == ':')
        {
            return;
        }

        var colon = line.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            ProcessField(line, "", output);
            return;
        }

        var valueStart = colon + 1;
        if (valueStart < line.Length && line[valueStart] == ' ')
        {
            valueStart++;
        }

        ProcessField(line[..colon], line[valueStart..], output);
    }

    private void ProcessField(string field, string value, List<EventStreamItem> output)
    {
        switch (field)
        {
            case "event":
                _eventType = value;
                break;
            case "data":
                _data.Append(value).Append('\n');
                break;
            case "id":
                if (!value.Contains('\0', StringComparison.Ordinal))
                {
                    _lastEventIdBuffer = value;
                }

                break;
            case "retry":
                if (value.Length > 0 && IsAsciiDigits(value) && long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ms))
                {
                    output.Add(new EventStreamItem.Retry(ms));
                }

                break;
        }
    }

    private void Dispatch(List<EventStreamItem> output)
    {
        LastEventId = _lastEventIdBuffer;
        if (_data.Length == 0)
        {
            _eventType = "";
            return;
        }

        _data.Length--;
        output.Add(new EventStreamItem.Message(_eventType.Length == 0 ? "message" : _eventType, _data.ToString(), LastEventId));
        _data.Clear();
        _eventType = "";
    }

    private static bool IsAsciiDigits(string value)
    {
        foreach (var c in value)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
