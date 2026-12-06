// SPDX-License-Identifier: Apache-2.0
using System.Collections;

namespace Starling.Css.Tokenizer;

/// <summary>
/// Tokens of a source text with the offset where each starts in the
/// preprocessed <see cref="Source"/> (CSS Syntax 3 §3.3).
/// </summary>
public sealed class CssTokenList : IReadOnlyList<CssToken>
{
    private readonly List<CssToken> _tokens;
    private readonly List<int> _starts;

    internal CssTokenList(string source, List<CssToken> tokens, List<int> starts)
    {
        Source = source;
        _tokens = tokens;
        _starts = starts;
    }

    /// <summary>The preprocessed text the offsets index.</summary>
    public string Source { get; }

    public int Count => _tokens.Count;

    public CssToken this[int index] => _tokens[index];

    /// <summary>The offset in <see cref="Source"/> where token
    /// <paramref name="index"/> starts.</summary>
    public int Start(int index) => _starts[index];

    public IEnumerator<CssToken> GetEnumerator() => _tokens.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
