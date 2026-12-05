// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>An XPath value that cannot have the type an operation needs, such as a node-set
/// operation on a number or an <see cref="XPathResult"/> accessor of another result type. Script
/// bindings report it as a JavaScript <c>TypeError</c>.</summary>
public sealed class XPathTypeException : Exception
{
    public XPathTypeException()
    {
    }

    public XPathTypeException(string message) : base(message)
    {
    }

    public XPathTypeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
