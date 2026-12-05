// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;
using Starling.Dom;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>A valid key path (IndexedDB §2.5): one string, or a non-empty
/// list of strings. Each string is empty or identifiers joined by periods.</summary>
public abstract class IdbKeyPath
{
    private IdbKeyPath() { }

    public sealed class Single : IdbKeyPath
    {
        internal Single(string path) => Path = path;

        public string Path { get; }
    }

    public sealed class Sequence : IdbKeyPath
    {
        internal Sequence(IReadOnlyList<string> paths) => Paths = paths;

        public IReadOnlyList<string> Paths { get; }
    }

    /// <summary>Validates a string key path. Throws a <c>SyntaxError</c> when it is not valid.</summary>
    public static IdbKeyPath FromString(string path) =>
        IsValid(path) ? new Single(path) : throw InvalidPath();

    /// <summary>Validates a sequence key path. Throws a <c>SyntaxError</c> when it
    /// is empty or holds a string that is not valid.</summary>
    public static IdbKeyPath FromSequence(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw InvalidPath();
        }

        foreach (var path in paths)
        {
            if (!IsValid(path))
            {
                throw InvalidPath();
            }
        }

        return new Sequence(paths.ToArray());
    }

    private static DomException InvalidPath() => DomException.Create("SyntaxError", "The key path is not valid.");

    private static bool IsValid(string path)
    {
        if (path.Length == 0)
        {
            return true;
        }

        foreach (var identifier in path.Split('.'))
        {
            if (!IsIdentifierName(identifier))
            {
                return false;
            }
        }

        return true;
    }

    // ECMAScript IdentifierName with literal code points only.
    private static bool IsIdentifierName(string identifier)
    {
        if (identifier.Length == 0)
        {
            return false;
        }

        var first = true;
        foreach (var rune in identifier.EnumerateRunes())
        {
            if (!(first ? IsIdentifierStart(rune) : IsIdentifierPart(rune)))
            {
                return false;
            }

            first = false;
        }

        return true;
    }

    private static bool IsIdentifierStart(Rune rune) =>
        rune.Value is '$' or '_'
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber;

    private static bool IsIdentifierPart(Rune rune) =>
        IsIdentifierStart(rune)
        || rune.Value is 0x200C or 0x200D
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;

    /// <summary>IndexedDB §7.1 "evaluate a key path on a value". Null means failure.</summary>
    public SerializedValue? Evaluate(SerializedValue value)
    {
        if (this is Single single)
        {
            return EvaluatePath(value, single.Path);
        }

        var paths = ((Sequence)this).Paths;
        var result = new SerializedValue.Array((uint)paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            if (EvaluatePath(value, paths[i]) is not { } item)
            {
                return null;
            }

            result.Properties.Add(i.ToString(CultureInfo.InvariantCulture), item);
        }

        return result;
    }

    private static SerializedValue? EvaluatePath(SerializedValue value, string path)
    {
        if (path.Length == 0)
        {
            return value;
        }

        foreach (var identifier in path.Split('.'))
        {
            SerializedValue? next = (value, identifier) switch
            {
                (SerializedValue.Text text, "length") => new SerializedValue.Number(text.Value.Length),
                (SerializedValue.Array array, "length") => new SerializedValue.Number(array.Length),
                (SerializedValue.Blob blob, "size") => new SerializedValue.Number(blob.Bytes.Length),
                (SerializedValue.Blob blob, "type") => new SerializedValue.Text(blob.Type),
                (SerializedValue.File file, "size") => new SerializedValue.Number(file.Bytes.Length),
                (SerializedValue.File file, "type") => new SerializedValue.Text(file.Type),
                (SerializedValue.File file, "name") => new SerializedValue.Text(file.Name),
                (SerializedValue.File file, "lastModified") => new SerializedValue.Number(file.LastModified),
                _ => OwnProperty(value, identifier),
            };
            if (next is null or SerializedValue.Undefined)
            {
                return null;
            }

            value = next;
        }

        return value;
    }

    private static SerializedValue? OwnProperty(SerializedValue value, string identifier) => value switch
    {
        SerializedValue.Object o => o.Properties.GetValueOrDefault(identifier),
        SerializedValue.Array a => a.Properties.GetValueOrDefault(identifier),
        _ => null,
    };

    /// <summary>IndexedDB §7.1 "extract a key from a value using a key path".</summary>
    public IdbExtraction Extract(SerializedValue value, bool multiEntry = false)
    {
        if (Evaluate(value) is not { } evaluated)
        {
            return IdbExtraction.Missing.Instance;
        }

        var key = multiEntry ? IdbValueKeys.ToMultiEntryKey(evaluated) : IdbValueKeys.ToKey(evaluated);
        return key is null ? IdbExtraction.Invalid.Instance : new IdbExtraction.Found(key);
    }

    /// <summary>IndexedDB §7.2 "check that a key could be injected into a value".
    /// Only a string key path can be used with a key generator.</summary>
    internal static bool CanInject(SerializedValue value, string path)
    {
        var identifiers = path.Split('.');
        for (var i = 0; i < identifiers.Length - 1; i++)
        {
            if (value is not (SerializedValue.Object or SerializedValue.Array))
            {
                return false;
            }

            if (OwnProperty(value, identifiers[i]) is not { } next)
            {
                return true;
            }

            value = next;
        }

        return value is SerializedValue.Object or SerializedValue.Array;
    }

    /// <summary>IndexedDB §7.2 "inject a key into a value using a key path".
    /// <see cref="CanInject"/> returned true for the same arguments.</summary>
    internal static void Inject(SerializedValue value, IdbKey key, string path)
    {
        var identifiers = path.Split('.');
        for (var i = 0; i < identifiers.Length - 1; i++)
        {
            var properties = Properties(value);
            if (!properties.TryGetValue(identifiers[i], out var next))
            {
                next = new SerializedValue.Object();
                properties.Add(identifiers[i], next);
            }

            value = next;
        }

        Properties(value)[identifiers[^1]] = IdbValueKeys.ToValue(key);
    }

    private static Dictionary<string, SerializedValue> Properties(SerializedValue value) => value switch
    {
        SerializedValue.Object o => o.Properties,
        SerializedValue.Array a => a.Properties,
        _ => throw new InvalidOperationException("The key path does not lead to an object."),
    };
}

/// <summary>The outcome of extracting a key with a key path.</summary>
public abstract class IdbExtraction
{
    private IdbExtraction() { }

    public sealed class Found(IdbKey key) : IdbExtraction
    {
        public IdbKey Key { get; } = key;
    }

    /// <summary>The key path led to a value that is not a valid key.</summary>
    public sealed class Invalid : IdbExtraction
    {
        private Invalid() { }

        public static Invalid Instance { get; } = new();
    }

    /// <summary>The key path did not lead to a value.</summary>
    public sealed class Missing : IdbExtraction
    {
        private Missing() { }

        public static Missing Instance { get; } = new();
    }
}
