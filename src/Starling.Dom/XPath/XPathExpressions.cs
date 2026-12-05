// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>§1 expression context: the context node, position and size.</summary>
internal readonly record struct XPathContext(Node Node, int Position, int Size);

internal abstract class XPathExpr
{
    public abstract XPathValue Evaluate(XPathContext context);

    public IReadOnlyList<Node> EvaluateNodeSet(XPathContext context) =>
        Evaluate(context) is XPathNodeSet set ? set.Nodes : throw new XPathTypeException("The expression does not evaluate to a node-set.");
}

internal sealed class XPathLiteral(XPathValue value) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) => value;
}

internal sealed class XPathOr(XPathExpr left, XPathExpr right) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) =>
        XPathBoolean.Of(left.Evaluate(context).ToBoolean() || right.Evaluate(context).ToBoolean());
}

internal sealed class XPathAnd(XPathExpr left, XPathExpr right) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) =>
        XPathBoolean.Of(left.Evaluate(context).ToBoolean() && right.Evaluate(context).ToBoolean());
}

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

/// <summary>§3.4 equality and relational expressions.</summary>
internal sealed class XPathCompare(XPathComparison op, XPathExpr left, XPathExpr right) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) =>
        XPathBoolean.Of(Compare(op, left.Evaluate(context), right.Evaluate(context)));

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
internal sealed class XPathArithmeticExpr(XPathArithmetic op, XPathExpr left, XPathExpr right) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        double x = left.Evaluate(context).ToNumber();
        double y = right.Evaluate(context).ToNumber();
        return new XPathNumber(op switch
        {
            XPathArithmetic.Add => x + y,
            XPathArithmetic.Subtract => x - y,
            XPathArithmetic.Multiply => x * y,
            XPathArithmetic.Divide => x / y,
            _ => x % y,
        });
    }
}

internal sealed class XPathNegate(XPathExpr operand) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) => new XPathNumber(-operand.Evaluate(context).ToNumber());
}

internal sealed class XPathUnion(XPathExpr left, XPathExpr right) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
        var nodes = new List<Node>(left.EvaluateNodeSet(context));
        nodes.AddRange(right.EvaluateNodeSet(context));
        return new XPathNodeSet(XPathTree.SortUnique(nodes));
    }
}

internal sealed class XPathFunctionCall(XPathFunction function, XPathExpr[] arguments) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context) => function.Invoke(context, arguments);
}

/// <summary>§3.3 FilterExpr: a primary expression filtered by predicates along the child axis.</summary>
internal sealed class XPathFilter(XPathExpr primary, XPathExpr[] predicates) : XPathExpr
{
    public override XPathValue Evaluate(XPathContext context)
    {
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

    // §2.4: a number selects the node at that proximity position; anything else converts to boolean.
    public static List<Node> ApplyPredicate(IReadOnlyList<Node> nodes, XPathExpr predicate)
    {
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
