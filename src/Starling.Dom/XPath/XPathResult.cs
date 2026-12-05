// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>DOM XPath <c>XPathResult</c>: one evaluation result, converted to a requested type.
/// Node results are in document order for every node result type.</summary>
public sealed class XPathResult
{
    public const int AnyType = 0;
    public const int NumberType = 1;
    public const int StringType = 2;
    public const int BooleanType = 3;
    public const int UnorderedNodeIteratorType = 4;
    public const int OrderedNodeIteratorType = 5;
    public const int UnorderedNodeSnapshotType = 6;
    public const int OrderedNodeSnapshotType = 7;
    public const int AnyUnorderedNodeType = 8;
    public const int FirstOrderedNodeType = 9;

    private readonly XPathValue _value;
    private readonly Document? _document;
    private readonly int _documentVersion;
    private int _iteratorIndex;

    private XPathResult(int resultType, XPathValue value, Document? document)
    {
        ResultType = resultType;
        _value = value;
        _document = document;
        _documentVersion = document?.MutationVersion ?? 0;
    }

    /// <summary>Converts <paramref name="value"/> to <paramref name="requestedType"/> with the XPath
    /// conversion functions. <see cref="AnyType"/> keeps the natural type and gives
    /// <see cref="UnorderedNodeIteratorType"/> for a node-set.</summary>
    /// <exception cref="XPathTypeException">A node result type was requested for a value that is not a node-set.</exception>
    /// <exception cref="DomException">"NotSupportedError" for an unknown result type.</exception>
    internal static XPathResult Create(XPathValue value, int requestedType, Node contextNode)
    {
        var document = contextNode as Document ?? contextNode.OwnerDocument;
        switch (requestedType)
        {
            case AnyType:
                int natural = value switch
                {
                    XPathNumber => NumberType,
                    XPathString => StringType,
                    XPathBoolean => BooleanType,
                    _ => UnorderedNodeIteratorType,
                };
                return new XPathResult(natural, value, document);
            case NumberType:
                return new XPathResult(NumberType, new XPathNumber(value.ToNumber()), document);
            case StringType:
                return new XPathResult(StringType, new XPathString(value.ToStringValue()), document);
            case BooleanType:
                return new XPathResult(BooleanType, XPathBoolean.Of(value.ToBoolean()), document);
            case >= UnorderedNodeIteratorType and <= FirstOrderedNodeType:
                if (value is not XPathNodeSet)
                {
                    throw new XPathTypeException("The result is not a node-set, so it cannot be converted to the requested type.");
                }

                return new XPathResult(requestedType, value, document);
            default:
                throw DomException.Create("NotSupportedError", $"{requestedType} is not a valid XPathResult type.");
        }
    }

    /// <summary>One of the type constants other than <see cref="AnyType"/>.</summary>
    public int ResultType { get; }

    public double NumberValue => ResultType == NumberType
        ? ((XPathNumber)_value).Value
        : throw new XPathTypeException("The result type is not a number.");

    public string StringValue => ResultType == StringType
        ? ((XPathString)_value).Value
        : throw new XPathTypeException("The result type is not a string.");

    public bool BooleanValue => ResultType == BooleanType
        ? ((XPathBoolean)_value).Value
        : throw new XPathTypeException("The result type is not a boolean.");

    /// <summary>The first node in document order, or null for an empty node-set.</summary>
    public Node? SingleNodeValue => ResultType is AnyUnorderedNodeType or FirstOrderedNodeType
        ? Nodes is [var first, ..] ? first : null
        : throw new XPathTypeException("The result type is not a single node.");

    /// <summary>True for an iterator result whose document changed after evaluation.</summary>
    public bool InvalidIteratorState => IsIterator && _document is not null && _document.MutationVersion != _documentVersion;

    public int SnapshotLength => IsSnapshot
        ? Nodes.Count
        : throw new XPathTypeException("The result type is not a snapshot.");

    /// <summary>The next node, or null after the last one.</summary>
    /// <exception cref="DomException">"InvalidStateError" when the document changed after evaluation.</exception>
    public Node? IterateNext()
    {
        if (!IsIterator)
        {
            throw new XPathTypeException("The result type is not an iterator.");
        }

        if (InvalidIteratorState)
        {
            throw DomException.Create("InvalidStateError", "The document has mutated since the result was returned.");
        }

        return _iteratorIndex < Nodes.Count ? Nodes[_iteratorIndex++] : null;
    }

    /// <summary>The node at <paramref name="index"/>, or null when the index is out of range.</summary>
    public Node? SnapshotItem(int index)
    {
        if (!IsSnapshot)
        {
            throw new XPathTypeException("The result type is not a snapshot.");
        }

        return (uint)index < (uint)Nodes.Count ? Nodes[index] : null;
    }

    private bool IsIterator => ResultType is UnorderedNodeIteratorType or OrderedNodeIteratorType;

    private bool IsSnapshot => ResultType is UnorderedNodeSnapshotType or OrderedNodeSnapshotType;

    private IReadOnlyList<Node> Nodes => ((XPathNodeSet)_value).Nodes;
}
