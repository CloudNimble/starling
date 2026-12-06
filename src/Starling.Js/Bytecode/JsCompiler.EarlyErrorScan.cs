// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Ast;
using Starling.Js.Lex;

namespace Starling.Js.Bytecode;

public sealed partial class JsCompiler
{
    /// <summary>
    /// Decides whether a function can be compiled later without hiding an
    /// early error.
    /// </summary>
    /// <remarks>
    /// The parser reports most early errors. The compiler reports the rest
    /// while it emits a body: a <c>break</c> or <c>continue</c> with no
    /// target, an invalid assignment, update or destructuring target, a
    /// private name that no enclosing class declares, <c>delete</c> of a
    /// private name, and <c>arguments</c> in a class field initializer. The
    /// scan accepts only source that provably has none of these. It may
    /// reject valid source; a rejected function compiles with its enclosing
    /// code, which then reports any error as before. It must never accept
    /// source that the compiler rejects.
    /// </remarks>
    private sealed class EarlyErrorScan
    {
        private enum TargetKind
        {
            Unset = 0,
            Loop,
            Switch,
            Block,
        }

        private readonly record struct JumpTarget(TargetKind Kind, List<string> Labels);

        private readonly List<HashSet<string>> _privateScopes = [];

        /// <summary>Private names used that no class inside the scanned code declares.</summary>
        private HashSet<string>? _freePrivateNames;

        /// <summary>The statements around the current one that a <c>break</c>
        /// or <c>continue</c> can target, within the current function.</summary>
        private List<JumpTarget> _targets = [];

        /// <summary>How deep one function's own code may nest and still
        /// compile later. A first call can come with little native stack
        /// left; shallow code compiles within the reserve that the VM keeps.</summary>
        private const int MaxDepth = 200;

        /// <summary>Nesting depth of the current node within its function.</summary>
        private int _depth;

        private bool _rejected;

        /// <summary>True when compiling the function cannot report an early
        /// error. <paramref name="privateNames"/> are the private names in
        /// scope around the function.</summary>
        public static bool Accepts(IReadOnlyList<Expression> parameters, IReadOnlyList<Statement> body,
            IReadOnlyDictionary<string, string>? privateNames)
            => Scan(parameters, body, out var freePrivateNames) && DeclaresAll(privateNames, freePrivateNames);

        /// <summary>True when compiling the function cannot report an early
        /// error, provided the code around it declares each of
        /// <paramref name="freePrivateNames"/>.</summary>
        public static bool Scan(IReadOnlyList<Expression> parameters, IReadOnlyList<Statement> body,
            out string[] freePrivateNames)
        {
            var scan = new EarlyErrorScan();
            scan.Function(parameters, body);
            freePrivateNames = scan._freePrivateNames is { } names ? [.. names] : [];
            return !scan._rejected;
        }

        public static bool DeclaresAll(IReadOnlyDictionary<string, string>? privateNames, string[] names)
        {
            foreach (var name in NodeLists.Each(names))
            {
                if (privateNames is null || !privateNames.ContainsKey(name))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A nested function that an earlier scan accepted.</summary>
        private void PreParsedFunction(PreParsedFunctionBody body)
        {
            foreach (var name in NodeLists.Each(body.Outcome.FreePrivateNames))
            {
                PrivateName(name);
            }
        }

        private void Function(IReadOnlyList<Expression> parameters, FunctionBody body)
        {
            switch (body)
            {
                case ParsedFunctionBody parsed:
                    Function(parameters, parsed.Block.Body);
                    return;
                case PreParsedFunctionBody preParsed:
                    PreParsedFunction(preParsed);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        private void Function(IReadOnlyList<Expression> parameters, IReadOnlyList<Statement> body)
        {
            var outerTargets = _targets;
            var outerDepth = _depth;
            _targets = [];
            _depth = 0;
            foreach (var parameter in NodeLists.Each(parameters))
            {
                Expr(parameter);
            }

            Statements(body);
            _targets = outerTargets;
            _depth = outerDepth;
        }

        private void Statements(IReadOnlyList<Statement> statements)
        {
            foreach (var statement in NodeLists.Each(statements))
            {
                Stmt(statement);
            }
        }

        private void Within(TargetKind kind, List<string> labels, Statement body)
        {
            _targets.Add(new JumpTarget(kind, labels));
            Stmt(body);
            _targets.RemoveAt(_targets.Count - 1);
        }

        private static readonly List<string> NoLabels = [];

        private void Stmt(Statement? statement, List<string>? labels = null)
        {
            if (_rejected || statement is null)
            {
                return;
            }

            Parse.NestingGuard.Ensure(statement);
            if (++_depth > MaxDepth)
            {
                _rejected = true;
            }
            else
            {
                StmtAt(statement, labels);
            }

            _depth--;
        }

        private void StmtAt(Statement statement, List<string>? labels)
        {
            var own = labels ?? NoLabels;
            switch (statement)
            {
                case EmptyStatement or DebuggerStatement:
                    return;
                case LabeledStatement labeled:
                    Stmt(labeled.Body, [.. own, labeled.Label]);
                    return;
                case WhileStatement loop:
                    Expr(loop.Test);
                    Within(TargetKind.Loop, own, loop.Body);
                    return;
                case DoWhileStatement loop:
                    Within(TargetKind.Loop, own, loop.Body);
                    Expr(loop.Test);
                    return;
                case ForStatement loop:
                    switch (loop.Init)
                    {
                        case null:
                            break;
                        case Statement init:
                            Stmt(init);
                            break;
                        case Expression init:
                            Expr(init);
                            break;
                        default:
                            _rejected = true;
                            return;
                    }

                    Expr(loop.Test);
                    Expr(loop.Update);
                    Within(TargetKind.Loop, own, loop.Body);
                    return;
                case ForInStatement loop:
                    ForHead(loop.Left);
                    Expr(loop.Right);
                    Within(TargetKind.Loop, own, loop.Body);
                    return;
                case ForOfStatement loop:
                    ForHead(loop.Left);
                    Expr(loop.Right);
                    Within(TargetKind.Loop, own, loop.Body);
                    return;
                case SwitchStatement switchStatement:
                    Expr(switchStatement.Discriminant);
                    _targets.Add(new JumpTarget(TargetKind.Switch, own));
                    foreach (var clause in NodeLists.Each(switchStatement.Cases))
                    {
                        Expr(clause.Test);
                        Statements(clause.Consequent);
                    }

                    _targets.RemoveAt(_targets.Count - 1);
                    return;
                case BreakStatement jump:
                    _rejected = !HasTarget(jump.Label, isBreak: true);
                    return;
                case ContinueStatement jump:
                    _rejected = !HasTarget(jump.Label, isBreak: false);
                    return;
            }

            // Any other statement is a break-only target for its own labels.
            if (own.Count > 0)
            {
                _targets.Add(new JumpTarget(TargetKind.Block, own));
                Stmt(statement);
                _targets.RemoveAt(_targets.Count - 1);
                return;
            }

            switch (statement)
            {
                case BlockStatement block:
                    Statements(block.Body);
                    return;
                case ExpressionStatement expression:
                    Expr(expression.Expression);
                    return;
                case ReturnStatement returnStatement:
                    Expr(returnStatement.Argument);
                    return;
                case ThrowStatement throwStatement:
                    Expr(throwStatement.Argument);
                    return;
                case IfStatement ifStatement:
                    Expr(ifStatement.Test);
                    Stmt(ifStatement.Consequent);
                    Stmt(ifStatement.Alternate);
                    return;
                case TryStatement tryStatement:
                    Stmt(tryStatement.Block);
                    if (tryStatement.Handler is { } handler)
                    {
                        Expr(handler.Param);
                        Stmt(handler.Body);
                    }

                    Stmt(tryStatement.Finalizer);
                    return;
                case WithStatement with:
                    Expr(with.Object);
                    Stmt(with.Body);
                    return;
                case VariableDeclaration declaration:
                    foreach (var declarator in NodeLists.Each(declaration.Declarations))
                    {
                        Expr(declarator.Id);
                        Expr(declarator.Init);
                    }

                    return;
                case FunctionDeclaration function:
                    Function(function.Params, function.Body);
                    return;
                case ClassDeclaration classDeclaration:
                    Class(classDeclaration.BaseClass, classDeclaration.Decorators, classDeclaration.Body);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        private bool HasTarget(string? label, bool isBreak)
        {
            for (var i = _targets.Count - 1; i >= 0; i--)
            {
                var target = _targets[i];
                if (label is null)
                {
                    if (target.Kind == TargetKind.Loop || (isBreak && target.Kind == TargetKind.Switch))
                    {
                        return true;
                    }
                }
                else if (target.Labels.Contains(label))
                {
                    return isBreak || target.Kind == TargetKind.Loop;
                }
            }

            return false;
        }

        private void ForHead(AstNode left)
        {
            switch (left)
            {
                case VariableDeclaration declaration:
                    Stmt(declaration);
                    return;
                case Expression target:
                    AssignmentTarget(target);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        /// <summary>The left side of an assignment, or a leaf of a
        /// destructuring assignment. Only the shapes that the compiler stores
        /// to pass.</summary>
        private void AssignmentTarget(Expression? target)
        {
            if (_rejected || target is null)
            {
                return;
            }

            Parse.NestingGuard.Ensure(target);
            if (++_depth > MaxDepth)
            {
                _rejected = true;
            }
            else
            {
                AssignmentTargetAt(target);
            }

            _depth--;
        }

        private void AssignmentTargetAt(Expression target)
        {
            switch (target)
            {
                case Identifier:
                    return;
                case MemberExpression or SuperPropertyExpression:
                    Expr(target);
                    return;
                case AssignmentExpression { Op: JsTokenKind.Eq } defaulted:
                    AssignmentTarget(defaulted.Target);
                    Expr(defaulted.Value);
                    return;
                case AssignmentPattern defaulted:
                    AssignmentTarget(defaulted.Target);
                    Expr(defaulted.Default);
                    return;
                case SpreadElement spread:
                    AssignmentTarget(spread.Argument);
                    return;
                case RestElement rest:
                    AssignmentTarget(rest.Argument);
                    return;
                case ArrayExpression array:
                    foreach (var element in NodeLists.Each(array.Elements))
                    {
                        AssignmentTarget(element);
                    }

                    return;
                case ObjectExpression obj:
                    foreach (var property in NodeLists.Each(obj.Properties))
                    {
                        if (property.Kind != MethodKind.Method || property.IsMethod)
                        {
                            _rejected = true;
                            return;
                        }

                        if (property.Computed)
                        {
                            Expr(property.Key);
                        }

                        AssignmentTarget(property.Value);
                    }

                    return;
                case ArrayPattern array:
                    foreach (var element in NodeLists.Each(array.Elements))
                    {
                        switch (element)
                        {
                            case ArrayPatternHole:
                                break;
                            case ArrayPatternBindingElement binding:
                                AssignmentTarget(binding.Target);
                                Expr(binding.Default);
                                break;
                            case ArrayPatternRestElement rest:
                                AssignmentTarget(rest.Target);
                                break;
                            default:
                                _rejected = true;
                                return;
                        }
                    }

                    return;
                case ObjectPattern obj:
                    foreach (var property in NodeLists.Each(obj.Properties))
                    {
                        if (property.Computed)
                        {
                            Expr(property.Key);
                        }

                        AssignmentTarget(property.Target);
                        Expr(property.Default);
                    }

                    AssignmentTarget(obj.Rest?.Argument);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        private void PrivateName(string name)
        {
            for (var i = _privateScopes.Count - 1; i >= 0; i--)
            {
                if (_privateScopes[i].Contains(name))
                {
                    return;
                }
            }

            (_freePrivateNames ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        }

        private void Expressions(IReadOnlyList<Expression?> expressions)
        {
            foreach (var expression in NodeLists.Each(expressions))
            {
                Expr(expression);
            }
        }

        private void Expr(Expression? expression)
        {
            if (_rejected || expression is null)
            {
                return;
            }

            Parse.NestingGuard.Ensure(expression);
            if (++_depth > MaxDepth)
            {
                _rejected = true;
            }
            else
            {
                ExprAt(expression);
            }

            _depth--;
        }

        private void ExprAt(Expression expression)
        {
            switch (expression)
            {
                case Identifier or NumericLiteral or BigIntLiteral or StringLiteral or BooleanLiteral or NullLiteral
                    or RegExpLiteral or ThisExpression or NewTargetExpression or ImportMetaExpression
                    or DisposeOperation:
                    return;
                case ArrayExpression array:
                    Expressions(array.Elements);
                    return;
                case ObjectExpression obj:
                    foreach (var property in NodeLists.Each(obj.Properties))
                    {
                        if (property.Computed)
                        {
                            Expr(property.Key);
                        }

                        Expr(property.Value);
                    }

                    return;
                case BinaryExpression binary:
                    Expr(binary.Left);
                    Expr(binary.Right);
                    return;
                case LogicalExpression logical:
                    Expr(logical.Left);
                    Expr(logical.Right);
                    return;
                case UnaryExpression unary:
                    if (unary.Op == JsTokenKind.Delete
                        && unary.Argument is MemberExpression { Computed: false, Property: PrivateNameExpression })
                    {
                        _rejected = true;
                        return;
                    }

                    Expr(unary.Argument);
                    return;
                case UpdateExpression update:
                    if (update.Argument is not (Identifier or MemberExpression or SuperPropertyExpression))
                    {
                        _rejected = true;
                        return;
                    }

                    Expr(update.Argument);
                    return;
                case AssignmentExpression assignment:
                    if (assignment.Op != JsTokenKind.Eq
                        && assignment.Target is not (Identifier or MemberExpression or SuperPropertyExpression))
                    {
                        _rejected = true;
                        return;
                    }

                    AssignmentTarget(assignment.Target);
                    Expr(assignment.Value);
                    return;
                case ConditionalExpression conditional:
                    Expr(conditional.Test);
                    Expr(conditional.Consequent);
                    Expr(conditional.Alternate);
                    return;
                case SequenceExpression sequence:
                    Expressions(sequence.Expressions);
                    return;
                case MemberExpression member:
                    Expr(member.Object);
                    if (member.Computed)
                    {
                        Expr(member.Property);
                    }
                    else if (member.Property is PrivateNameExpression privateName)
                    {
                        PrivateName(privateName.Name);
                    }

                    return;
                case PrivateInExpression privateIn:
                    PrivateName(privateIn.Name);
                    Expr(privateIn.Object);
                    return;
                case CallExpression call:
                    Expr(call.Callee);
                    Expressions(call.Arguments);
                    return;
                case NewExpression construct:
                    Expr(construct.Callee);
                    Expressions(construct.Arguments);
                    return;
                case SuperCallExpression superCall:
                    Expressions(superCall.Arguments);
                    return;
                case SuperPropertyExpression superProperty:
                    if (superProperty.Computed)
                    {
                        Expr(superProperty.Property);
                    }

                    return;
                case SpreadElement spread:
                    Expr(spread.Argument);
                    return;
                case RestElement rest:
                    Expr(rest.Argument);
                    return;
                case YieldExpression yield:
                    Expr(yield.Argument);
                    return;
                case AwaitExpression await:
                    Expr(await.Argument);
                    return;
                case TemplateLiteral template:
                    Expressions(template.Expressions);
                    return;
                case TaggedTemplateExpression tagged:
                    Expr(tagged.Tag);
                    Expr(tagged.Quasi);
                    return;
                case ImportCallExpression import:
                    Expr(import.Specifier);
                    Expr(import.Options);
                    return;
                case FunctionExpression function:
                    Function(function.Params, function.Body);
                    return;
                case ArrowFunctionExpression arrow:
                    ArrowFunction(arrow);
                    return;
                case ClassExpression classExpression:
                    Class(classExpression.BaseClass, classExpression.Decorators, classExpression.Body);
                    return;
                case AssignmentPattern defaulted:
                    Expr(defaulted.Target);
                    Expr(defaulted.Default);
                    return;
                case ArrayPattern array:
                    foreach (var element in NodeLists.Each(array.Elements))
                    {
                        switch (element)
                        {
                            case ArrayPatternHole:
                                break;
                            case ArrayPatternBindingElement binding:
                                Expr(binding.Target);
                                Expr(binding.Default);
                                break;
                            case ArrayPatternRestElement rest:
                                Expr(rest.Target);
                                break;
                            default:
                                _rejected = true;
                                return;
                        }
                    }

                    return;
                case ObjectPattern obj:
                    foreach (var property in NodeLists.Each(obj.Properties))
                    {
                        if (property.Computed)
                        {
                            Expr(property.Key);
                        }

                        Expr(property.Target);
                        Expr(property.Default);
                    }

                    Expr(obj.Rest?.Argument);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        private void ArrowFunction(ArrowFunctionExpression arrow)
        {
            switch (arrow.Body)
            {
                case BlockStatement block:
                    Function(arrow.Params, block.Body);
                    return;
                case PreParsedFunctionBody preParsed:
                    PreParsedFunction(preParsed);
                    return;
                case Expression concise:
                    Expressions(arrow.Params);
                    Expr(concise);
                    return;
                default:
                    _rejected = true;
                    return;
            }
        }

        private void Class(Expression? baseClass, IReadOnlyList<Expression> decorators, ClassBody body)
        {
            // The heritage and the class decorators run outside the class's
            // private names; everything in the body runs inside them.
            Expressions(decorators);
            Expr(baseClass);

            var names = new HashSet<string>(StringComparer.Ordinal);
            AddPrivateName(body.Constructor?.Key);
            foreach (var method in NodeLists.Each(body.Methods))
            {
                AddPrivateName(method.Key);
            }

            foreach (var field in NodeLists.Each(body.Fields))
            {
                AddPrivateName(field.Key);
            }

            _privateScopes.Add(names);
            if (body.Constructor is { } constructor)
            {
                Function(constructor.Params, constructor.Body);
            }

            foreach (var method in NodeLists.Each(body.Methods))
            {
                Expressions(method.Decorators);
                if (method.Computed)
                {
                    Expr(method.Key);
                }

                Function(method.Params, method.Body);
            }

            foreach (var field in NodeLists.Each(body.Fields))
            {
                Expressions(field.Decorators);
                if (field.Computed)
                {
                    Expr(field.Key);
                }

                if (field.Initializer is { } initializer)
                {
                    if (CaptureAnalysis.ContainsArguments(initializer))
                    {
                        _rejected = true;
                        return;
                    }

                    Expr(initializer);
                }
            }

            foreach (var block in NodeLists.Each(body.StaticBlocks))
            {
                Function([], block.Body);
            }

            _privateScopes.RemoveAt(_privateScopes.Count - 1);

            void AddPrivateName(Expression? key)
            {
                if (key is PrivateNameExpression privateName)
                {
                    names.Add(privateName.Name);
                }
            }
        }
    }
}
