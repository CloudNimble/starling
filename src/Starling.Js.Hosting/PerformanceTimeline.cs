// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Dom;

namespace Starling.Js.Hosting;

/// <summary>Performance Timeline 2 §3. <see cref="Detail"/> holds a script
/// value owned by the bindings; this module never reads it.</summary>
public class PerformanceEntry
{
    internal PerformanceEntry(string name, string entryType, double startTime, double duration, object? detail)
    {
        Name = name;
        EntryType = entryType;
        StartTime = startTime;
        Duration = duration;
        Detail = detail;
    }

    public string Name { get; }
    public string EntryType { get; }
    public double StartTime { get; }
    public double Duration { get; }
    public object? Detail { get; }
}

public sealed class PerformanceMark : PerformanceEntry
{
    public PerformanceMark(string name, double startTime, object? detail)
        : base(name, "mark", startTime, 0, detail)
    {
    }
}

public sealed class PerformanceMeasure : PerformanceEntry
{
    internal PerformanceMeasure(string name, double startTime, double duration, object? detail)
        : base(name, "measure", startTime, duration, detail)
    {
    }
}

public sealed class PerformanceObserverEntryList(IReadOnlyList<PerformanceEntry> entries)
{
    public IReadOnlyList<PerformanceEntry> GetEntries() => PerformanceTimeline.Filter(entries, null, null);
    public IReadOnlyList<PerformanceEntry> GetEntriesByType(string type) => PerformanceTimeline.Filter(entries, null, type);
    public IReadOnlyList<PerformanceEntry> GetEntriesByName(string name, string? type) => PerformanceTimeline.Filter(entries, name, type);
}

/// <summary>Performance Timeline 2 §4. The bindings attach the callback.</summary>
public sealed class PerformanceObserver
{
    private enum ObserverType { Undefined, Single, Multiple }

    private ObserverType _type;
    private readonly List<PerformanceEntry> _buffer = [];
    internal readonly HashSet<string> Types = new(StringComparer.Ordinal);
    internal bool RequiresDroppedEntries;

    internal void Append(PerformanceEntry entry) => _buffer.Add(entry);

    public IReadOnlyList<PerformanceEntry> TakeRecords()
    {
        var copy = _buffer.ToArray();
        _buffer.Clear();
        return copy;
    }

    /// <summary>§4.2 steps 4–7, after the caller checked the dictionary
    /// members. Returns false when this call registers no type.</summary>
    /// <exception cref="DomException">InvalidModificationError: the calls mix
    /// <c>entryTypes</c> and <c>type</c>.</exception>
    public bool Observe(PerformanceTimeline timeline, IReadOnlyList<string>? entryTypes, string? type, bool buffered)
    {
        if (_type == ObserverType.Undefined)
        {
            _type = entryTypes is not null ? ObserverType.Multiple : ObserverType.Single;
        }
        if ((_type == ObserverType.Single) != (entryTypes is null))
        {
            throw DomException.Create("InvalidModificationError", "PerformanceObserver.observe: an observer takes either entryTypes or type, not both.");
        }

        RequiresDroppedEntries = true;
        if (entryTypes is not null)
        {
            var supported = entryTypes.Where(PerformanceTimeline.SupportedEntryTypeSet.Contains).ToArray();
            if (supported.Length == 0)
            {
                return false;
            }

            Types.Clear();
            Types.UnionWith(supported);
            timeline.Register(this);
            return true;
        }

        if (!PerformanceTimeline.SupportedEntryTypeSet.Contains(type!))
        {
            return false;
        }

        Types.Add(type!);
        timeline.Register(this);
        if (buffered)
        {
            _buffer.AddRange(timeline.Entries.Where(e => e.EntryType == type));
            timeline.QueueObserverTask();
        }

        return true;
    }

    internal void Clear()
    {
        _buffer.Clear();
        Types.Clear();
    }
}

/// <summary>The performance entry buffer and registered observers of one
/// global object (Performance Timeline 2 §2), with User Timing 3 marks and
/// measures.</summary>
public sealed class PerformanceTimeline(WindowPerformance clock, Action<Action> queueTask)
{
    /// <summary>The entry types the engine produces, in alphabetical order.</summary>
    public static IReadOnlyList<string> SupportedEntryTypes { get; } = ["mark", "measure"];

    internal static readonly FrozenSet<string> SupportedEntryTypeSet = SupportedEntryTypes.ToFrozenSet(StringComparer.Ordinal);

    // User Timing 3 §4.1 step 1.1: the PerformanceTiming attribute names.
    private static readonly FrozenSet<string> TimingAttributes = new[]
    {
        "navigationStart", "unloadEventStart", "unloadEventEnd", "redirectStart", "redirectEnd",
        "fetchStart", "domainLookupStart", "domainLookupEnd", "connectStart", "connectEnd",
        "secureConnectionStart", "requestStart", "responseStart", "responseEnd",
        "domLoading", "domInteractive", "domContentLoadedEventStart", "domContentLoadedEventEnd",
        "domComplete", "loadEventStart", "loadEventEnd",
    }.ToFrozenSet(StringComparer.Ordinal);

    private readonly List<PerformanceEntry> _entries = [];
    private readonly List<PerformanceObserver> _observers = [];
    private bool _taskQueued;

    internal IReadOnlyList<PerformanceEntry> Entries => _entries;

    /// <summary>True while an observer task is queued and not yet run.</summary>
    public bool HasPendingDelivery => _taskQueued;

    /// <summary>Called once per observer with entries in the observer task:
    /// the observer, its records and the dropped-entries count (null after the
    /// first delivery).</summary>
    public Action<PerformanceObserver, PerformanceObserverEntryList, int?>? Deliver { get; set; }

    public double Now() => clock.Now();

    /// <summary>User Timing 3 §4.1: a mark that is not stored.</summary>
    /// <exception cref="DomException">SyntaxError: the name is a
    /// PerformanceTiming attribute.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The start time is
    /// negative (TypeError).</exception>
    public PerformanceMark CreateMark(string name, double? startTime, object? detail)
    {
        if (TimingAttributes.Contains(name))
        {
            throw DomException.Create("SyntaxError", $"'{name}' is a PerformanceTiming attribute name.");
        }
        if (startTime < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startTime), "PerformanceMark: startTime must not be negative.");
        }

        return new PerformanceMark(name, startTime ?? clock.Now(), detail);
    }

    /// <summary>User Timing 3 §3.1.1: create and queue a mark.</summary>
    public PerformanceMark Mark(string name, double? startTime, object? detail)
    {
        var mark = CreateMark(name, startTime, detail);
        Queue(mark);
        return mark;
    }

    /// <summary>A measure start or end: a mark name or a time.</summary>
    public readonly record struct TimePoint(string? MarkName, double Time)
    {
        public static TimePoint Mark(string name) => new(name, 0);
        public static TimePoint At(double time) => new(null, time);
    }

    /// <summary>User Timing 3 §3.1.3 steps 3–11, after the caller checked the
    /// options dictionary.</summary>
    /// <exception cref="DomException">SyntaxError: an unknown mark name.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A negative time (TypeError).</exception>
    public PerformanceMeasure Measure(string name, TimePoint? start, TimePoint? end, double? duration, object? detail)
    {
        if (duration is { } checkedDuration)
        {
            Convert(TimePoint.At(checkedDuration));
        }

        double endTime = end is { } e ? Convert(e)
            : start is { } s0 && duration is { } d0 ? Convert(s0) + d0
            : clock.Now();
        double startTime = start is { } s ? Convert(s)
            : duration is { } d && end is not null ? endTime - d
            : 0;
        var measure = new PerformanceMeasure(name, startTime, endTime - startTime, detail);
        Queue(measure);
        return measure;
    }

    // User Timing 3 §3.1.4 "convert a mark to a timestamp".
    private double Convert(TimePoint point)
    {
        if (point.MarkName is not { } markName)
        {
            if (point.Time < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(point), "performance.measure: a time must not be negative.");
            }
            return point.Time;
        }
        if (TimingAttributes.Contains(markName))
        {
            // Every legacy timing field reads the navigation start.
            return 0;
        }
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            if (_entries[i] is PerformanceMark mark && mark.Name == markName)
            {
                return mark.StartTime;
            }
        }

        throw DomException.Create("SyntaxError", $"performance.measure: no mark named '{markName}'.");
    }

    public void ClearMarks(string? name) => _entries.RemoveAll(e => e is PerformanceMark && (name is null || e.Name == name));

    public void ClearMeasures(string? name) => _entries.RemoveAll(e => e is PerformanceMeasure && (name is null || e.Name == name));

    public IReadOnlyList<PerformanceEntry> GetEntries() => Filter(_entries, null, null);
    public IReadOnlyList<PerformanceEntry> GetEntriesByType(string type) => Filter(_entries, null, type);
    public IReadOnlyList<PerformanceEntry> GetEntriesByName(string name, string? type) => Filter(_entries, name, type);

    public void Disconnect(PerformanceObserver observer)
    {
        _observers.Remove(observer);
        observer.Clear();
    }

    internal void Register(PerformanceObserver observer)
    {
        if (!_observers.Contains(observer))
        {
            _observers.Add(observer);
        }
    }

    // Performance Timeline 2 §5.1. User Timing buffers are unbounded.
    private void Queue(PerformanceEntry entry)
    {
        foreach (var observer in _observers)
        {
            if (observer.Types.Contains(entry.EntryType))
            {
                observer.Append(entry);
            }
        }

        _entries.Add(entry);
        QueueObserverTask();
    }

    // §5.3.
    internal void QueueObserverTask()
    {
        if (_taskQueued)
        {
            return;
        }

        _taskQueued = true;
        queueTask(() =>
        {
            _taskQueued = false;
            foreach (var observer in _observers.ToArray())
            {
                var entries = observer.TakeRecords();
                if (entries.Count == 0)
                {
                    continue;
                }

                int? dropped = observer.RequiresDroppedEntries ? 0 : null;
                observer.RequiresDroppedEntries = false;
                Deliver?.Invoke(observer, new PerformanceObserverEntryList(entries), dropped);
            }
        });
    }

    // §5.5. A stable sort keeps insertion order for equal start times.
    internal static IReadOnlyList<PerformanceEntry> Filter(IReadOnlyList<PerformanceEntry> entries, string? name, string? type) =>
        entries.Where(e => (type is null || e.EntryType == type) && (name is null || e.Name == name))
            .OrderBy(e => e.StartTime)
            .ToArray();
}
