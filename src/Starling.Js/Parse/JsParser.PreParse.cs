// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Ast;
using Starling.Js.Bytecode;
using Starling.Js.Lex;

namespace Starling.Js.Parse;

/// <summary>
/// The parser state that a function body's parse reads. Taken where the body
/// begins, it lets the body be parsed again alone, with the same result.
/// </summary>
internal readonly record struct BodyContext
{
    public required bool IsArrow { get; init; }

    /// <summary>The code around the body is expected to run during the load,
    /// and the function is expected to be called at once.</summary>
    public required bool RunsNow { get; init; }

    public required bool Strict { get; init; }

    public required bool InAsync { get; init; }

    public required bool InGenerator { get; init; }

    public required bool ModuleTopAwait { get; init; }

    public required bool Module { get; init; }

    public required bool InFieldInitializer { get; init; }

    public required bool ForbidLabelledFunction { get; init; }

    public required int SuperPropertyDepth { get; init; }

    public required int NewTargetDepth { get; init; }

    public required int DerivedConstructorDepth { get; init; }

    public required int BaseClassContextDepth { get; init; }

    public required int FunctionDepth { get; init; }
}

/// <summary>
/// Pre-parsing: a function body that is not expected to run during the load
/// is checked in full and then kept only as a <see cref="PreParsedFunctionBody"/>.
/// </summary>
/// <remarks>
/// <para>The pre-parse is the ordinary parse of the body. Every early error is
/// reported by the same code that reports it in an eager parse, and the
/// record's facts come from the analyses the compiler runs on a parsed body.
/// The statements become garbage as soon as the function's parse ends.</para>
/// <para>A body is parsed again at the function's first call, from the same
/// position and parser state. The bodies nested in it that the first parse
/// pre-parsed are skipped, not parsed a second time.</para>
/// </remarks>
public ref partial struct JsParser
{
    /// <summary>Where a body's parse began.</summary>
    private readonly record struct BodyEntry(
        BodyContext Context, int PreParsedMark, int ParenthesizedMark, int SpreadMark, long AllocatedBefore, long DiscardedBefore);

    /// <summary>The result of <see cref="ParseFunctionBody"/>. <see cref="Entry"/>
    /// is null when the parser does not pre-parse, or when the body was a known
    /// pre-parsed body and was skipped. <see cref="ContainsUseStrict"/> is
    /// §15.2.1 ContainsUseStrict: the body's own directive prologue has
    /// <c>"use strict"</c>.</summary>
    private readonly record struct ParsedBody(FunctionBody Body, bool Strict, bool ContainsUseStrict, BodyEntry? Entry);

    private void MarkParenthesized(Expression expression)
    {
        if (_parenthesized.Add(expression))
        {
            _parenthesizedLog?.Add(expression);
        }
    }

    private void MarkSpreadFollowedByComma(SpreadElement spread)
    {
        if (_spreadFollowedByComma.Add(spread))
        {
            _spreadLog?.Add(spread);
        }
    }

    /// <summary>Is a function expression or arrow that starts after a token of
    /// <paramref name="precededBy"/> expected to be called at once? True for the
    /// common wrapper shapes <c>(function(){…})()</c>, <c>!function(){…}()</c>,
    /// <c>(() =&gt; {…})()</c>, and for a function inside the arguments of a
    /// call in code that runs during the load.</summary>
    private bool ExpectRunsNow(JsTokenKind precededBy) =>
        _runsNow && (_callArgumentDepth > 0 || precededBy is JsTokenKind.LParen or JsTokenKind.Bang);

    /// <summary>Is the function that just ended called right away? Read with
    /// the token after the function current.</summary>
    private bool IsCalledAtOnce()
    {
        if (_current.Kind == JsTokenKind.LParen)
        {
            return true;
        }

        return _current.Kind == JsTokenKind.RParen && _lex.Peek().Kind is JsTokenKind.LParen or JsTokenKind.Dot;
    }

    /// <summary>Take the state <see cref="ParseFunctionBody"/> reads, at the
    /// body's opening brace.</summary>
    private BodyEntry? EnterBody(bool arrow, bool runsNow)
    {
        if (!PreParseFunctions)
        {
            return null;
        }

        var context = new BodyContext
        {
            IsArrow = arrow,
            RunsNow = runsNow,
            Strict = _strict,
            InAsync = _inAsync,
            InGenerator = _inGenerator,
            ModuleTopAwait = _moduleTopAwait,
            Module = _module,
            InFieldInitializer = _inFieldInitializer,
            ForbidLabelledFunction = _forbidLabelledFunction,
            SuperPropertyDepth = _superPropertyDepth,
            NewTargetDepth = _newTargetDepth,
            DerivedConstructorDepth = _derivedConstructorDepth,
            BaseClassContextDepth = _baseClassContextDepth,
            FunctionDepth = _functionDepth,
        };
        _preParsed ??= [];
        _parenthesizedLog ??= [];
        _spreadLog ??= [];
        return new BodyEntry(context, _preParsed.Count, _parenthesizedLog.Count, _spreadLog.Count,
            GC.GetAllocatedBytesForCurrentThread(), DiscardedBytes);
    }

    /// <summary>If the next body is one that an earlier parse pre-parsed, skip
    /// it and give its record.</summary>
    private bool TrySkipKnownBody(out PreParsedFunctionBody known)
    {
        if (_knownInner is { } inner && _nextKnownInner < inner.Length
            && inner[_nextKnownInner].Start.Offset == _current.Start.Offset)
        {
            known = inner[_nextKnownInner++];
            _lex.Seek(known.End);
            _current = _lex.Next();
            _previousKind = JsTokenKind.RBrace;
            return true;
        }

        known = null!;
        return false;
    }

    /// <summary>The body of a function whose parameters and body passed every
    /// check: the parsed statements, or a pre-parsed record of them when the
    /// function is not expected to run during the load.</summary>
    /// <param name="parameters">The function's parameters.</param>
    /// <param name="parsed">The result of <see cref="ParseFunctionBody"/>.</param>
    /// <param name="function">Where the function's node starts.</param>
    /// <param name="expression">The function is an expression or an arrow,
    /// which the code after it may call at once.</param>
    private FunctionBody FinishBody(IReadOnlyList<Expression> parameters, ParsedBody parsed, JsPosition function, bool expression)
    {
        if (parsed.Body is not ParsedFunctionBody body || parsed.Entry is not { } entry)
        {
            return parsed.Body;
        }

        // A short body is pre-parsed too: keeping its tree costs the load more
        // in allocation and collection than parsing it again at a call.
        if (entry.Context.RunsNow || body.End.Offset - function.Offset >= JsCompiler.DeferredSourceLimit
            || (expression && IsCalledAtOnce()))
        {
            return body;
        }

        var statements = body.Block.Body;
        if (!JsCompiler.CanCompileLater(parameters, statements, out var freePrivateNames))
        {
            return body;
        }

        var facts = new CaptureAnalysis().Describe(parameters, statements);
        ArrowBodyFacts? arrow = entry.Context.IsArrow ? CaptureAnalysis.DescribeArrowBody(statements) : null;
        var inner = _preParsed!.GetRange(entry.PreParsedMark, _preParsed.Count - entry.PreParsedMark).ToArray();
        _preParsed.RemoveRange(entry.PreParsedMark, inner.Length);
        Forget(_parenthesized, _parenthesizedLog!, entry.ParenthesizedMark);
        Forget(_spreadFollowedByComma, _spreadLog!, entry.SpreadMark);

        // The nested bodies this one discarded are inside this one's window.
        DiscardedBytes = entry.DiscardedBefore + GC.GetAllocatedBytesForCurrentThread() - entry.AllocatedBefore;

        var outcome = new BodyOutcome(parsed.Strict, parsed.ContainsUseStrict, facts, freePrivateNames, arrow);
        var record = new PreParsedFunctionBody(body.Start, body.End, _lex.SourceMemory, entry.Context, outcome, inner, BodyBudget);
        _preParsed.Add(record);
        return record;
    }

    private static void Forget(HashSet<Expression> set, List<Expression> log, int mark)
    {
        for (var i = mark; i < log.Count; i++)
        {
            set.Remove(log[i]);
        }

        log.RemoveRange(mark, log.Count - mark);
    }

    /// <summary>The statements of a pre-parsed body: those a first call kept in
    /// the tree, or a new parse of the body. A new parse is kept in the tree
    /// when the cache entry that holds the tree has room for it.</summary>
    /// <exception cref="JsParseException">Too little native stack is left; a
    /// later call may succeed.</exception>
    internal static BlockStatement BodyOf(PreParsedFunctionBody body)
    {
        if (body.Published is { } published)
        {
            return published;
        }

        if (body.Budget is not { } budget)
        {
            return ParseBody(body);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var block = ParseBody(body);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (!budget.TryCharge(bytes))
        {
            return block;
        }

        var kept = body.Publish(block);
        if (!ReferenceEquals(kept, block))
        {
            budget.Refund(bytes);
        }

        return kept;
    }

    /// <summary>Parse a pre-parsed body again. The parse starts at the body's
    /// opening brace with the parser state of the first parse, so it builds the
    /// tree the first parse built before it discarded it.</summary>
    /// <exception cref="JsParseException">Too little native stack is left; a
    /// later call may succeed.</exception>
    internal static BlockStatement ParseBody(PreParsedFunctionBody body)
    {
        var context = body.Context;
        var lexer = new JsLexer(body.Source, ThrowingLexErrorSink.Instance);
        if (context.Module)
        {
            lexer.RestartAsModule();
        }

        lexer.Seek(body.Start);
        var parser = new JsParser(lexer) { PreParseFunctions = true, BodyBudget = body.Budget };
        parser._knownInner = body.Inner;
        parser._strict = context.Strict;
        parser._inAsync = context.InAsync;
        parser._inGenerator = context.InGenerator;
        parser._moduleTopAwait = context.ModuleTopAwait;
        parser._module = context.Module;
        parser._inFieldInitializer = context.InFieldInitializer;
        parser._forbidLabelledFunction = context.ForbidLabelledFunction;
        parser._superPropertyDepth = context.SuperPropertyDepth;
        parser._newTargetDepth = context.NewTargetDepth;
        parser._derivedConstructorDepth = context.DerivedConstructorDepth;
        parser._baseClassContextDepth = context.BaseClassContextDepth;
        parser._functionDepth = context.FunctionDepth;

        ParsedBody parsed;
        try
        {
            parsed = parser.ParseFunctionBody(context.IsArrow, context.RunsNow);
            parser.CheckNoPendingCoverInit();
        }
        catch (JsParseException ex) when (!ex.IsNestingLimit)
        {
            throw new InvalidOperationException("A pre-parsed function body failed to parse again.", ex);
        }

        if (parsed.Body is not ParsedFunctionBody parsedBody || parsedBody.End != body.End
            || parsed.Strict != body.Outcome.Strict || parser._nextKnownInner != body.Inner.Length)
        {
            throw new InvalidOperationException("A pre-parsed function body parsed again to a different tree.");
        }

        return parsedBody.Block;
    }
}
