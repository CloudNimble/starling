// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Starling.Js.Ast;
using Starling.Js.Lex;

namespace Starling.Js.Bytecode;

/// <summary>
/// Compiling a function body apart from the code that encloses it.
/// </summary>
/// <remarks>
/// The enclosing compiler emits the closure for a nested function without
/// compiling its body. Before it moves on it records, in an
/// <see cref="EnclosingScope"/>, every binding the body can reach and every
/// other fact the body's compiler would have asked it. The body then compiles
/// from that record alone, at the function's first call, and the result does
/// not depend on when that is.
/// </remarks>
public sealed partial class JsCompiler
{
    /// <summary>A function whose source is this long or longer compiles with
    /// its enclosing code. A shorter function cannot reach a 16-bit bytecode
    /// limit, so compiling it later cannot fail on one.</summary>
    internal const int DeferredSourceLimit = 16 * 1024;

    /// <summary>What lies outside the function a compiler emits.</summary>
    private abstract class Enclosure;

    /// <summary>The enclosing function is being compiled now and answers
    /// lookups as they come.</summary>
    private sealed class LiveEnclosure(JsCompiler parent) : Enclosure
    {
        public JsCompiler Parent { get; } = parent;
    }

    /// <summary>The enclosing function was compiled earlier and left a record.</summary>
    private sealed class RecordedEnclosure(EnclosingScope scope) : Enclosure
    {
        public EnclosingScope Scope { get; } = scope;
    }

    /// <summary>One enclosing binding that a function captures: where the
    /// creating frame finds its cell, and how the function must treat it.</summary>
    private readonly record struct CapturedBinding(string Name, UpvalueRef Source, bool IsLexical, bool IsImmutable)
    {
        public required bool IsFnSelfName { get; init; }

        /// <summary>See <see cref="DeclaringFunctionDepth"/>.</summary>
        public required int DeclaringDepth { get; init; }
    }

    /// <summary>Everything a function body needs from the code around it,
    /// fixed at the point where the enclosing code creates the function.</summary>
    private sealed class EnclosingScope
    {
        /// <summary>The function's upvalue table, in index order. It holds
        /// each free name of the function and of the functions nested in it
        /// that an enclosing scope binds.</summary>
        public required CapturedBinding[] Captures { get; init; }

        /// <summary>The <see cref="Chunk.FunctionDepth"/> of the function.</summary>
        public required int FunctionDepth { get; init; }

        /// <summary>The depth of the outermost enclosing code.</summary>
        public required int RootFunctionDepth { get; init; }

        public required JsPosition SourcePosition { get; init; }

        public required string? SourcePath { get; init; }

        /// <summary>The number of <c>with</c> statements around the function.</summary>
        public required int WithDepth { get; init; }

        public required bool EvalVarsMayShadow { get; init; }

        /// <summary>The enclosing code is function code, perhaps through arrows.</summary>
        public required bool InFunctionCode { get; init; }

        /// <summary>The private names in scope, name to mangled key, or null.</summary>
        public required IReadOnlyDictionary<string, string>? PrivateNames { get; init; }

        public required IReadOnlySet<string>? CallerScopeNames { get; init; }

        public required IReadOnlySet<string>? CallerOwnNames { get; init; }

        public required int CallerOuterWithCount { get; init; }
    }

    private JsCompiler? LiveParent => (_enclosure as LiveEnclosure)?.Parent;

    /// <summary>What every compile of one syntax tree finds the same: the free
    /// names of each nested function and whether its body can defer. A tree
    /// from <see cref="Parse.ParsedSourceCache"/> compiles once per load, so a
    /// later load walks only the code it emits, not every nested body.</summary>
    /// <remarks>Only a compile of a whole script or module uses it. A function
    /// compiled at its first call does not, so it does not keep the enclosing
    /// tree alive.</remarks>
    private sealed class TreeFacts
    {
        private static readonly ConditionalWeakTable<Program, TreeFacts> s_byTree = new();

        public ConcurrentDictionary<(object Params, object Body), CaptureAnalysis.FunctionFacts> FreeNames { get; } =
            CaptureAnalysis.NewTreeFacts();

        /// <summary>Whether each nested function passes the early-error scan.</summary>
        public ConcurrentDictionary<AstNode, bool> Accepted { get; } = new(ReferenceEqualityComparer.Instance);

        public static TreeFacts Of(Program program) => s_byTree.GetValue(program, static _ => new TreeFacts());
    }

    /// <summary>Null when the code compiles apart from a whole tree.</summary>
    private readonly TreeFacts? _treeFacts;

    /// <summary>The root compiler of a whole script or module.</summary>
    private JsCompiler(TreeFacts treeFacts)
    {
        _treeFacts = treeFacts;
        _captureAnalysis = new CaptureAnalysis(treeFacts.FreeNames);
    }

    /// <summary>Compiler for a function body that is compiled from a record
    /// of its enclosing scope.</summary>
    private JsCompiler(EnclosingScope scope, CaptureAnalysis captureAnalysis, bool earlyErrorsChecked)
    {
        _enclosure = new RecordedEnclosure(scope);
        _captureAnalysis = captureAnalysis;
        _b.FunctionDepth = scope.FunctionDepth;
        _b.SourcePosition = scope.SourcePosition;
        _b.SourcePath = scope.SourcePath;
        _callerScopeNames = scope.CallerScopeNames;
        _b.CallerOwnNames = scope.CallerOwnNames;
        _b.CallerOuterWithCount = scope.CallerOuterWithCount;
        _earlyErrorsChecked = earlyErrorsChecked;
        foreach (var capture in NodeLists.Each(scope.Captures))
        {
            _upvalueByName[capture.Name] = _upvalues.Count;
            _upvalues.Add(capture.Source);
        }
    }

    /// <summary>True when an earlier pass already reported the early errors of
    /// the code this compiler emits, nested functions included.</summary>
    private readonly bool _earlyErrorsChecked;

    private bool EnclosingBindsFnSelfName(string name) => _enclosure switch
    {
        LiveEnclosure live => live.Parent.IsFnSelfNameResolved(name),
        RecordedEnclosure recorded => _upvalueByName.TryGetValue(name, out var index)
            && recorded.Scope.Captures[index].IsFnSelfName,
        _ => false,
    };

    /// <summary>The function depth of the nearest scope, from this compiler
    /// outward, that binds <paramref name="name"/>; the depth of the outermost
    /// code when none does.</summary>
    private int DeclaringDepthFromHere(string name)
    {
        Parse.NestingGuard.Ensure();
        if (TryResolveLocal(name, out _))
        {
            return _b.FunctionDepth;
        }

        return _enclosure switch
        {
            LiveEnclosure live => live.Parent.DeclaringDepthFromHere(name),
            RecordedEnclosure recorded => _upvalueByName.TryGetValue(name, out var index)
                ? recorded.Scope.Captures[index].DeclaringDepth
                : recorded.Scope.RootFunctionDepth,
            _ => _b.FunctionDepth,
        };
    }

    private int RootFunctionDepth => _enclosure switch
    {
        LiveEnclosure live => live.Parent.RootFunctionDepth,
        RecordedEnclosure recorded => recorded.Scope.RootFunctionDepth,
        _ => _b.FunctionDepth,
    };

    /// <summary>§19.2.1.1 step 6 — is this code inside non-arrow function
    /// code, perhaps through enclosing arrows? Direct eval code counts as its
    /// caller's code.</summary>
    private bool IsInFunctionCode()
    {
        Parse.NestingGuard.Ensure();
        if (!_b.IsArrow)
        {
            return _enclosure is not null || _callerScopeNames is not null;
        }

        return _enclosure switch
        {
            LiveEnclosure live => live.Parent.IsInFunctionCode(),
            RecordedEnclosure recorded => recorded.Scope.InFunctionCode,
            _ => _callerScopeNames is not null,
        };
    }

    /// <summary>Record what a function created at this point of the enclosing
    /// code can reach. Resolving a name here captures it in this compiler and
    /// its live parents, exactly as compiling the body here would.</summary>
    private EnclosingScope DescribeScopeFor(
        IReadOnlyList<Expression> parameters, FunctionBody body, bool isArrow)
    {
        var facts = _captureAnalysis.Describe(parameters, body);
        var captures = new List<CapturedBinding>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in facts.FreeNames)
        {
            if (seen.Add(name))
            {
                Capture(name);
            }
        }

        // §10.2.1.1 — an arrow reads the `this` of the nearest ordinary function.
        if (isArrow && seen.Add(LexicalThisName))
        {
            Capture(LexicalThisName);
        }

        // §19.2.1.1 — a direct eval in the function sees every enclosing
        // binding, not only the names the function's own source mentions. The
        // innermost binding of a name hides the outer ones, in a cell or not.
        if (facts.CallsEval)
        {
            for (var compiler = this; compiler is not null; compiler = compiler.LiveParent)
            {
                for (var i = compiler._scopes.Count - 1; i >= 0; i--)
                {
                    foreach (var (name, _) in compiler._scopes[i])
                    {
                        if (seen.Add(name))
                        {
                            Capture(name);
                        }
                    }
                }

                foreach (var name in NodeLists.Each(compiler._upvalueByName.Keys.ToArray()))
                {
                    if (seen.Add(name))
                    {
                        Capture(name);
                    }
                }
            }
        }

        if (captures.Count > 65535)
        {
            throw _b.TooLarge("more than 65535 captured variables");
        }

        return new EnclosingScope
        {
            Captures = [.. captures],
            FunctionDepth = _b.FunctionDepth + 1,
            RootFunctionDepth = RootFunctionDepth,
            SourcePosition = _b.SourcePosition,
            SourcePath = _b.SourcePath,
            WithDepth = _withDepth,
            EvalVarsMayShadow = _evalVarsMayShadow,
            InFunctionCode = IsInFunctionCode(),
            PrivateNames = FlattenPrivateScopes(),
            CallerScopeNames = _callerScopeNames,
            CallerOwnNames = _b.CallerOwnNames,
            CallerOuterWithCount = _b.CallerOuterWithCount,
        };

        void Capture(string name)
        {
            UpvalueRef source;
            bool isLexical;
            bool isImmutable;
            if (!HoldsCell(name))
            {
                return;
            }

            if (TryResolveLocal(name, out var slot))
            {
                source = new UpvalueRef(IsLocalCapture: true, Index: slot);
                isLexical = IsLexicalLocalSlot(slot);
                isImmutable = IsConstLocalSlot(slot);
            }
            else if (TryResolveUpvalue(name, out var upvalue))
            {
                source = new UpvalueRef(IsLocalCapture: false, Index: upvalue);
                isLexical = IsLexicalUpvalue(upvalue);
                isImmutable = IsImmutableUpvalue(upvalue);
            }
            else
            {
                return;
            }

            captures.Add(new CapturedBinding(name, source, isLexical, isImmutable)
            {
                IsFnSelfName = IsFnSelfNameResolved(name),
                DeclaringDepth = DeclaringDepthFromHere(name),
            });
        }
    }

    /// <summary>Does the nearest binding of <paramref name="name"/>, from this
    /// compiler outward, live in a cell? Only a cell can be shared with a
    /// closure; a local that no nested function names stays out of one.</summary>
    private bool HoldsCell(string name)
    {
        Parse.NestingGuard.Ensure();
        if (TryResolveLocal(name, out var slot))
        {
            return _b.IsCaptured(slot);
        }

        return _upvalueByName.ContainsKey(name) || (LiveParent is { } parent && parent.HoldsCell(name));
    }

    /// <summary>The code of a nested function. The body compiles at the
    /// function's first call when that cannot change what script observes;
    /// otherwise it compiles now.</summary>
    private FunctionCode CodeFor(DeferredBody body, AstNode function,
        IReadOnlyList<Expression> parameters, FunctionBody functionBody)
    {
        var defer = function.End.Offset - function.Start.Offset < DeferredSourceLimit
            && (_earlyErrorsChecked || AcceptsEarlyErrors(function, parameters, functionBody, body.PrivateNames));
        return defer
            ? new FunctionCode(body)
            : new FunctionCode(body.Compile(_captureAnalysis, _earlyErrorsChecked));
    }

    /// <summary>Can a function with this source compile at its first call
    /// without hiding an early error? It can when this is true and the code
    /// around it declares each of <paramref name="freePrivateNames"/>.</summary>
    internal static bool CanCompileLater(IReadOnlyList<Expression> parameters, IReadOnlyList<Statement> body,
        out string[] freePrivateNames)
        => EarlyErrorScan.Scan(parameters, body, out freePrivateNames);

    private bool AcceptsEarlyErrors(AstNode function, IReadOnlyList<Expression> parameters,
        FunctionBody functionBody, IReadOnlyDictionary<string, string>? privateNames)
    {
        // The pre-parse accepted the body apart from the private names it
        // leaves to the code around it.
        if (functionBody is PreParsedFunctionBody preParsed)
        {
            return EarlyErrorScan.DeclaresAll(privateNames, preParsed.Outcome.FreePrivateNames);
        }

        var statements = StatementsOf(functionBody);
        if (_treeFacts is null)
        {
            return EarlyErrorScan.Accepts(parameters, statements, privateNames);
        }

        if (_treeFacts.Accepted.TryGetValue(function, out var accepted))
        {
            return accepted;
        }

        accepted = EarlyErrorScan.Accepts(parameters, statements, privateNames);
        _treeFacts.Accepted.TryAdd(function, accepted);
        return accepted;
    }

    /// <summary>Push the function object of a function declaration.</summary>
    private void EmitFunctionDeclarationValue(FunctionDeclaration fd)
    {
        _b.SourcePosition = fd.Start;
        var scope = DescribeScopeFor(fd.Params, fd.Body, isArrow: false);
        var code = CodeFor(new DeferredDeclaration(scope, fd), fd, fd.Params, fd.Body);
        EmitFunctionConstructor(fd.Name.Name, code, CountSimpleParams(fd.Params), SourcesOf(scope),
            ResolveFunctionKind(fd.Async, fd.Generator), fd.SourceText, isMethod: false);
    }

    /// <summary>The statements of a body that the parser built. The compiler
    /// emits a body only after <see cref="WithParsedBody(FunctionBody)"/>.</summary>
    private static IReadOnlyList<Statement> StatementsOf(FunctionBody body) => body is ParsedFunctionBody parsed
        ? parsed.Block.Body
        : throw new InvalidOperationException("A pre-parsed function body must be parsed before it compiles.");

    /// <summary>The body with its statements, parsing a pre-parsed body again.</summary>
    /// <exception cref="Parse.JsParseException">Too little native stack is left.</exception>
    private static ParsedFunctionBody WithParsedBody(FunctionBody body) => body switch
    {
        ParsedFunctionBody parsed => parsed,
        PreParsedFunctionBody preParsed => new ParsedFunctionBody(Parse.JsParser.ParseBody(preParsed)),
        _ => throw new InvalidOperationException($"Unknown function body {body.GetType().Name}."),
    };

    private static UpvalueRef[] SourcesOf(EnclosingScope scope)
    {
        var sources = new UpvalueRef[scope.Captures.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            sources[i] = scope.Captures[i].Source;
        }

        return sources;
    }

    /// <summary>A function body together with the record it compiles from.</summary>
    private abstract class DeferredBody(EnclosingScope scope) : PendingFunctionBody
    {
        protected EnclosingScope Scope { get; } = scope;

        // A fresh analysis: one shared with the enclosing code would keep
        // that code's whole syntax tree alive through its memo.
        public sealed override Chunk Compile() => Compile(new CaptureAnalysis(), earlyErrorsChecked: true);

        /// <summary>Compile with the capture analysis of the enclosing code,
        /// which may already hold this function's nested free names.</summary>
        public abstract Chunk Compile(CaptureAnalysis captureAnalysis, bool earlyErrorsChecked);

        public IReadOnlyDictionary<string, string>? PrivateNames => Scope.PrivateNames;
    }

    private sealed class DeferredDeclaration(EnclosingScope scope, FunctionDeclaration declaration)
        : DeferredBody(scope)
    {
        public override bool IsStrict => declaration.Strict;

        public override bool IsArrow => false;

        public override bool CapturesWith => Scope.WithDepth > 0;

        public override Chunk Compile(CaptureAnalysis captureAnalysis, bool earlyErrorsChecked)
        {
            var parsed = declaration with { Body = WithParsedBody(declaration.Body) };
            var sub = new JsCompiler(Scope, captureAnalysis, earlyErrorsChecked);
            sub._b.IsStrict = parsed.Strict;
            // §14.11 / §10.2.1 — a function declared inside a `with` keeps the
            // enclosing object Environment Records on its scope chain.
            sub.ConfigureWithCapture(Scope.WithDepth);
            sub.RunCaptureAnalysisForFunction(parsed.Params, StatementsOf(parsed.Body));
            sub.EmitFunctionBody(parsed);
            return sub._b.Build(parsed.Name.Name);
        }
    }

    private sealed class DeferredExpression(EnclosingScope scope, FunctionExpression expression, bool isArrow)
        : DeferredBody(scope)
    {
        public override bool IsStrict => expression.Strict;

        public override bool IsArrow => isArrow;

        public override bool CapturesWith => Scope.WithDepth > 0;

        public override Chunk Compile(CaptureAnalysis captureAnalysis, bool earlyErrorsChecked)
        {
            var parsed = expression with { Body = WithParsedBody(expression.Body) };
            var sub = new JsCompiler(Scope, captureAnalysis, earlyErrorsChecked);
            sub._b.IsStrict = parsed.Strict;
            // The VM gives an arrow closure the home object of the frame
            // that creates it, so the chunk must say that it is an arrow.
            sub._b.IsArrow = isArrow;
            sub.ConfigureWithCapture(Scope.WithDepth);
            sub.EmitFunctionExpressionBody(parsed, isArrow);
            return sub._b.Build(parsed.Name?.Name ?? "");
        }
    }

    private sealed class DeferredMethod(EnclosingScope scope, MethodDefinition method, string keyName)
        : DeferredBody(scope)
    {
        public override bool IsStrict => true;

        public override bool IsArrow => false;

        public override bool CapturesWith => false;

        public override Chunk Compile(CaptureAnalysis captureAnalysis, bool earlyErrorsChecked)
        {
            var parsed = method with { Body = WithParsedBody(method.Body) };
            var sub = new JsCompiler(Scope, captureAnalysis, earlyErrorsChecked);
            sub._b.IsStrict = true;
            sub._classMethodDepth = 1;
            sub.EmitMethodBody(parsed);
            return sub._b.Build(keyName);
        }
    }
}
