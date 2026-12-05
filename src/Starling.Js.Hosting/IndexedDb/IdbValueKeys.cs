// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>Key conversions on stored values (IndexedDB §7.3 and §7.4).
/// Stored values are structured clones, so no conversion runs script.</summary>
internal static class IdbValueKeys
{
    /// <summary>"Convert a value to a key". Null means the value is not a valid key.</summary>
    public static IdbKey? ToKey(SerializedValue value) => ToKey(value, new HashSet<SerializedValue>(ReferenceEqualityComparer.Instance), depth: 0);

    private static IdbKey? ToKey(SerializedValue value, HashSet<SerializedValue> seen, int depth)
    {
        switch (value)
        {
            case SerializedValue.Number n:
                return double.IsNaN(n.Value) ? null : new IdbKey.Number(n.Value);
            case SerializedValue.Date d:
                return double.IsNaN(d.Milliseconds) ? null : new IdbKey.Date(d.Milliseconds);
            case SerializedValue.Text t:
                return new IdbKey.Text(t.Value);
            case SerializedValue.Buffer b:
                return new IdbKey.Binary(b.Bytes);
            case SerializedValue.TypedArray a:
                return new IdbKey.Binary(a.Backing.Bytes.AsSpan(a.ByteOffset, a.Length * ElementWidth(a.Type)));
            case SerializedValue.DataView v:
                return new IdbKey.Binary(v.Backing.Bytes.AsSpan(v.ByteOffset, v.ByteLength));
            case SerializedValue.Array array:
                if (depth == IdbKey.MaxArrayDepth || !seen.Add(array))
                {
                    return null;
                }

                var keys = new List<IdbKey>();
                for (uint i = 0; i < array.Length; i++)
                {
                    if (!array.Properties.TryGetValue(i.ToString(CultureInfo.InvariantCulture), out var entry)
                        || ToKey(entry, seen, depth + 1) is not { } key)
                    {
                        return null;
                    }

                    keys.Add(key);
                }

                return new IdbKey.Array(keys);
            default:
                return null;
        }
    }

    /// <summary>"Convert a value to a multiEntry key": the members of a top-level
    /// array that are valid keys, without duplicates.</summary>
    public static IdbKey? ToMultiEntryKey(SerializedValue value)
    {
        if (value is not SerializedValue.Array array)
        {
            return ToKey(value);
        }

        var keys = new List<IdbKey>();
        var unique = new HashSet<IdbKey>();
        for (uint i = 0; i < array.Length; i++)
        {
            if (array.Properties.TryGetValue(i.ToString(CultureInfo.InvariantCulture), out var entry)
                && ToKey(entry, new HashSet<SerializedValue>(ReferenceEqualityComparer.Instance) { array }, depth: 1) is { } key
                && unique.Add(key))
            {
                keys.Add(key);
            }
        }

        return new IdbKey.Array(keys);
    }

    /// <summary>"Convert a key to a value", as a stored value.</summary>
    public static SerializedValue ToValue(IdbKey key)
    {
        switch (key)
        {
            case IdbKey.Number n:
                return new SerializedValue.Number(n.Value);
            case IdbKey.Date d:
                return new SerializedValue.Date(d.Milliseconds);
            case IdbKey.Text t:
                return new SerializedValue.Text(t.Value);
            case IdbKey.Binary b:
                return new SerializedValue.Buffer(b.Bytes.ToArray());
            default:
                var subkeys = ((IdbKey.Array)key).Subkeys;
                var array = new SerializedValue.Array((uint)subkeys.Count);
                for (var i = 0; i < subkeys.Count; i++)
                {
                    array.Properties.Add(i.ToString(CultureInfo.InvariantCulture), ToValue(subkeys[i]));
                }

                return array;
        }
    }

    private static int ElementWidth(SerializedValue.ElementType type) => type switch
    {
        SerializedValue.ElementType.Int8 or SerializedValue.ElementType.Uint8 or SerializedValue.ElementType.Uint8Clamped => 1,
        SerializedValue.ElementType.Int16 or SerializedValue.ElementType.Uint16 or SerializedValue.ElementType.Float16 => 2,
        SerializedValue.ElementType.Int32 or SerializedValue.ElementType.Uint32 or SerializedValue.ElementType.Float32 => 4,
        _ => 8,
    };
}
