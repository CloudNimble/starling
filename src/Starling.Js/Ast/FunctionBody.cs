// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Bytecode;
using Starling.Js.Lex;
using Starling.Js.Parse;

namespace Starling.Js.Ast;

/// <summary>
/// The <c>{ … }</c> body of a function or method: either its statements, or
/// what a pre-parse recorded about them.
/// </summary>
public abstract record FunctionBody(JsPosition Start, JsPosition End) : AstNode(Start, End);

/// <summary>A function body whose statements the parser built.</summary>
public sealed record ParsedFunctionBody(BlockStatement Block) : FunctionBody(Block.Start, Block.End);

/// <summary>
/// A function or arrow body that the parser checked without keeping its
/// syntax tree. It holds what the code around the function needs from the
/// body; the statements are parsed from the source when the function first
/// runs.
/// </summary>
/// <remarks>
/// The pre-parse reported every early error in the body, so parsing it again
/// cannot fail except on native stack depth.
/// </remarks>
public sealed record PreParsedFunctionBody : FunctionBody
{
    private readonly ParsedBlock _parsed = new();

    internal PreParsedFunctionBody(JsPosition start, JsPosition end, ReadOnlyMemory<char> source, BodyContext context,
        BodyOutcome outcome, PreParsedFunctionBody[] inner, ParsedSourceCache.BodyBudget? budget)
        : base(start, end)
    {
        Source = source;
        Context = context;
        Outcome = outcome;
        Inner = inner;
        Budget = budget;
    }

    /// <summary>The whole source text the function was parsed from.</summary>
    internal ReadOnlyMemory<char> Source { get; }

    /// <summary>The parser state where the body began.</summary>
    internal BodyContext Context { get; }

    internal BodyOutcome Outcome { get; }

    /// <summary>The pre-parsed bodies that parsing this body builds again,
    /// in source order: those nested in it but not in another of them.</summary>
    internal PreParsedFunctionBody[] Inner { get; }

    /// <summary>Charges the bodies kept in this tree to the cache entry that
    /// holds the tree; null when no cache holds it, and then no body is kept.</summary>
    internal ParsedSourceCache.BodyBudget? Budget { get; }

    /// <summary>The statements parsed again and kept in the tree; null until
    /// a first call publishes them.</summary>
    internal BlockStatement? Published => Volatile.Read(ref _parsed.Block);

    /// <summary>Keep <paramref name="block"/> unless another thread kept its
    /// own first. Returns the block that is kept.</summary>
    internal BlockStatement Publish(BlockStatement block) =>
        Interlocked.CompareExchange(ref _parsed.Block, block, null) ?? block;

    /// <summary>Holds the published block outside the record's fields, so
    /// publishing does not change the record's equality or hash code.</summary>
    private sealed class ParsedBlock
    {
        public BlockStatement? Block;
    }
}

/// <summary>What the pre-parse of a body found.</summary>
/// <param name="Strict">The function is strict: the code around the body is
/// strict, or the body's directive prologue makes it so.</param>
/// <param name="ContainsUseStrict">§15.2.1 ContainsUseStrict: the body's
/// directive prologue has <c>"use strict"</c>.</param>
/// <param name="Facts">The free names of the function and whether it or a
/// function nested in it calls <c>eval</c>.</param>
/// <param name="FreePrivateNames">The private names the body uses that no
/// class inside the body declares. An enclosing class must declare each.</param>
/// <param name="Arrow">Facts about an arrow's body; null for any other function.</param>
internal sealed record BodyOutcome(
    bool Strict, bool ContainsUseStrict, CaptureAnalysis.FunctionFacts Facts, string[] FreePrivateNames, ArrowBodyFacts? Arrow);

/// <summary>What the code around an arrow reads from the arrow's body, since
/// an arrow shares that code's <c>this</c>, <c>arguments</c> and direct-eval
/// scope. Each fact descends into nested arrows and stops at other functions.</summary>
/// <param name="ReadsThis">The body reads <c>this</c>, directly or through
/// <c>super</c>.</param>
/// <param name="NamesArguments">The body names <c>arguments</c>.</param>
/// <param name="NamesEval">The body names <c>eval</c>.</param>
/// <param name="ContainsArguments">§19.2.1.3 ContainsArguments: the body has
/// <c>arguments</c> as a reference or a binding.</param>
internal readonly record struct ArrowBodyFacts(bool ReadsThis, bool NamesArguments, bool NamesEval, bool ContainsArguments);
