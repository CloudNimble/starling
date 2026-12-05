// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom.XPath;

/// <summary>§1 expression context: the context node, position and size.</summary>
internal readonly record struct XPathContext(Node Node, int Position, int Size);

internal abstract class XPathExpr
{
    public abstract XPathValue Evaluate(XPathContext context);

    public IReadOnlyList<Node> EvaluateNodeSet(XPathContext context) =>
        Evaluate(context) is XPathNodeSet set ? set.Nodes : throw new XPathTypeException("The expression does not evaluate to a node-set.");

    /// <summary>Stops evaluation of a nested expression before the native stack runs out. A stack
    /// overflow cannot be caught and ends the host process. The parser runs the same probe, so
    /// only an evaluation that starts with less stack than its parse had reaches this.</summary>
    /// <exception cref="DomException">"SyntaxError" when too little stack is left.</exception>
    public static void EnsureStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw DomException.Create("SyntaxError", "The XPath expression is nested too deeply.");
        }
    }
}

internal sealed class XPathLiteral(XPathValue value) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) => value;
}

// Operator chains hold their operands in one array, so a long chain evaluates in a loop instead of
// recursing once per operator.

/// <summary><c>a or b or ...</c>, evaluated left to right until one operand is true.</summary>
internal sealed class XPathOr(XPathExpr[] operands) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        foreach (var operand in operands)
        {
            if (operand.Evaluate(context).ToBoolean())
            {
                return XPathBoolean.True;
            }
        }

        return XPathBoolean.False;
    }
}

/// <summary><c>a and b and ...</c>, evaluated left to right until one operand is false.</summary>
internal sealed class XPathAnd(XPathExpr[] operands) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        foreach (var operand in operands)
        {
            if (!operand.Evaluate(context).ToBoolean())
            {
                return XPathBoolean.False;
            }
        }

        return XPathBoolean.True;
    }
}

/// <summary>One operator of a left-associative chain and the operand to its right.</summary>
internal readonly record struct XPathOperand<TOperator>(TOperator Operator, XPathExpr Operand);

internal enum XPathComparison
{
    Unknown = 0,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

/// <summary>§3.4 equality and relational expressions. <c>a = b = c</c> compares the boolean result
/// of <c>a = b</c> with <c>c</c>.</summary>
internal sealed class XPathCompare(XPathExpr first, XPathOperand<XPathComparison>[] rest) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        var value = first.Evaluate(context);
        foreach (var (op, operand) in rest)
        {
            value = XPathBoolean.Of(Compare(op, value, operand.Evaluate(context)));
        }

        return value;
    }

    private static bool Compare(XPathComparison op, XPathValue a, XPathValue b)
    {
        if (a is XPathNodeSet setA && b is XPathNodeSet setB)
        {
            if (setA.Nodes.Count == 0 || setB.Nodes.Count == 0)
            {
                return false;
            }

            var values = new string[setB.Nodes.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = XPathTree.StringValue(setB.Nodes[i]);
            }

            foreach (var node in setA.Nodes)
            {
                var value = XPathTree.StringValue(node);
                foreach (var other in values)
                {
                    if (Atomic(op, new XPathString(value), new XPathString(other)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (a is XPathNodeSet set)
        {
            return CompareWithNodeSet(op, set, b, nodeSetOnLeft: true);
        }

        if (b is XPathNodeSet right)
        {
            return CompareWithNodeSet(op, right, a, nodeSetOnLeft: false);
        }

        return Atomic(op, a, b);
    }

    private static bool CompareWithNodeSet(XPathComparison op, XPathNodeSet set, XPathValue other, bool nodeSetOnLeft)
    {
        if (other is XPathBoolean)
        {
            var asBoolean = XPathBoolean.Of(set.ToBoolean());
            return nodeSetOnLeft ? Atomic(op, asBoolean, other) : Atomic(op, other, asBoolean);
        }

        foreach (var node in set.Nodes)
        {
            XPathValue value = other is XPathNumber
                ? new XPathNumber(XPathNumber.Parse(XPathTree.StringValue(node)))
                : new XPathString(XPathTree.StringValue(node));
            if (nodeSetOnLeft ? Atomic(op, value, other) : Atomic(op, other, value))
            {
                return true;
            }
        }

        return false;
    }

    // Neither operand is a node-set.
    private static bool Atomic(XPathComparison op, XPathValue a, XPathValue b)
    {
        if (op is XPathComparison.Equal or XPathComparison.NotEqual)
        {
            bool equal;
            if (a is XPathBoolean || b is XPathBoolean)
            {
                equal = a.ToBoolean() == b.ToBoolean();
            }
            else if (a is XPathNumber || b is XPathNumber)
            {
                equal = a.ToNumber() == b.ToNumber();
            }
            else
            {
                equal = string.Equals(a.ToStringValue(), b.ToStringValue(), StringComparison.Ordinal);
            }

            return op == XPathComparison.Equal ? equal : !equal;
        }

        double x = a.ToNumber();
        double y = b.ToNumber();
        return op switch
        {
            XPathComparison.Less => x < y,
            XPathComparison.LessOrEqual => x <= y,
            XPathComparison.Greater => x > y,
            _ => x >= y,
        };
    }
}

internal enum XPathArithmetic
{
    Unknown = 0,
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
}

/// <summary>§3.5 numeric expressions: IEEE 754 arithmetic, with <c>mod</c> truncating like
/// ECMAScript's <c>%</c>.</summary>
internal sealed class XPathArithmeticExpr(XPathExpr first, XPathOperand<XPathArithmetic>[] rest) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        double x = first.Evaluate(context).ToNumber();
        foreach (var (op, operand) in rest)
        {
            double y = operand.Evaluate(context).ToNumber();
            x = op switch
            {
                XPathArithmetic.Add => x + y,
                XPathArithmetic.Subtract => x - y,
                XPathArithmetic.Multiply => x * y,
                XPathArithmetic.Divide => x / y,
                _ => x % y,
            };
        }

        return new XPathNumber(x);
    }
}

/// <summary>A run of unary minus signs. An even run still converts its operand to a number.</summary>
internal sealed class XPathNegate(XPathExpr operand, bool negate) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        double value = operand.Evaluate(context).ToNumber();
        return new XPathNumber(negate ? -value : value);
    }
}

internal sealed class XPathUnion(XPathExpr[] operands) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        var nodes = new List<Node>();
        foreach (var operand in operands)
        {
            nodes.AddRange(operand.EvaluateNodeSet(context));
        }

        return new XPathNodeSet(XPathTree.SortUnique(nodes));
    }
}

internal sealed class XPathFunctionCall(XPathFunction function, XPathExpr[] arguments) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        return function.Invoke(context, arguments);
    }
}

/// <summary>§3.3 FilterExpr: a primary expression filtered by predicates along the child axis.</summary>
internal sealed class XPathFilter(XPathExpr primary, XPathExpr[] predicates) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        EnsureStack();
        var nodes = primary.EvaluateNodeSet(context);
        foreach (var predicate in predicates)
        {
            nodes = XPathStep.ApplyPredicate(nodes, predicate);
        }

        return new XPathNodeSet(nodes);
    }
}

/// <summary>§2 location path: steps from the context node, or for an absolute path from the root
/// of the context node's tree.</summary>
internal sealed class XPathLocationPath(bool absolute, XPathStep[] steps) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        IReadOnlyList<Node> nodes = [absolute ? XPathTree.Root(context.Node) : context.Node];
        return new XPathNodeSet(XPathStep.SelectAll(nodes, steps));
    }
}

/// <summary>§3.3 a filter expression followed by a relative location path.</summary>
internal sealed class XPathFilterPath(XPathExpr filter, XPathStep[] steps) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) =>
        new XPathNodeSet(XPathStep.SelectAll(filter.EvaluateNodeSet(context), steps));
}

/// <summary>§2.1 location step: an axis, a node test and predicates.</summary>
internal sealed class XPathStep(XPathAxis axis, XPathNodeTest test, XPathExpr[] predicates)
{
    public static IReadOnlyList<Node> SelectAll(IReadOnlyList<Node> nodes, XPathStep[] steps)
    {
        foreach (var step in steps)
        {
            nodes = step.Select(nodes);
        }

        return nodes;
    }

    public IReadOnlyList<Node> Select(IReadOnlyList<Node> contextNodes)
    {
        bool reverse = XPathTree.IsReverse(axis);
        var output = new List<Node>();
        foreach (var contextNode in contextNodes)
        {
            output.AddRange(Filter(contextNode));
        }

        if (contextNodes.Count == 1)
        {
            if (reverse)
            {
                output.Reverse();
            }

            return output;
        }

        return XPathTree.SortUnique(output);
    }

    // The nodes of one context node, in axis order, after every predicate.
    private List<Node> Filter(Node contextNode)
    {
        var nodes = new List<Node>();
        bool principalAttribute = axis == XPathAxis.Attribute;
        foreach (var node in XPathTree.Axis(axis, contextNode))
        {
            if (test.Matches(node, principalAttribute))
            {
                nodes.Add(node);
            }
        }

        foreach (var predicate in predicates)
        {
            nodes = ApplyPredicate(nodes, predicate);
        }

        return nodes;
    }

    // §2.4: a number selects the node at that proximity position. Anything else converts to boolean.
    public static List<Node> ApplyPredicate(IReadOnlyList<Node> nodes, XPathExpr predicate)
    {
        XPathExpr.EnsureStack();
        var kept = new List<Node>();
        for (int i = 0; i < nodes.Count; i++)
        {
            var value = predicate.Evaluate(new XPathContext(nodes[i], i + 1, nodes.Count));
            bool keep = value is XPathNumber number ? number.Value == i + 1 : value.ToBoolean();
            if (keep)
            {
                kept.Add(nodes[i]);
            }
        }

        return kept;
    }
}
