// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Dom;

namespace Starling.Html;

/// <summary>DOM Parsing §5.1 <c>XMLSerializer</c>.</summary>
public sealed class DomXmlSerializer
{
    /// <summary>DOM Parsing §5.1 <c>serializeToString</c>: the XML serialization
    /// of <paramref name="root"/> with "require well-formed" false, so it never
    /// throws for content that would not round-trip.</summary>
    public string SerializeToString(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return XmlMarkup.Serialize(root);
    }
}

/// <summary>DOM Parsing §5.2.1 XML serialization without the well-formed
/// checks.</summary>
internal sealed class XmlMarkup
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private readonly StringBuilder _markup = new();
    private int _prefixIndex = 1;

    private XmlMarkup()
    {
    }

    public static string Serialize(Node node)
    {
        var serializer = new XmlMarkup();
        var map = new PrefixMap();
        map.Add(XmlNamespace, "xml");
        serializer.SerializeNode(node, null, map);
        return serializer._markup.ToString();
    }

    private void SerializeNode(Node node, string? @namespace, PrefixMap map)
    {
        switch (node)
        {
            case Element element:
                SerializeElement(element, @namespace, map);
                break;
            case Document or DocumentFragment:
                SerializeChildren(node, @namespace, map);
                break;
            case DocumentType doctype:
                SerializeDoctype(doctype);
                break;
            case Comment comment:
                _markup.Append("<!--").Append(comment.Data).Append("-->");
                break;
            case CData cdata:
                _markup.Append("<![CDATA[").Append(cdata.Data).Append("]]>");
                break;
            case ProcessingInstruction instruction:
                _markup.Append("<?").Append(instruction.Target).Append(' ').Append(instruction.Data).Append("?>");
                break;
            case Text text:
                AppendEscapedText(text.Data);
                break;
        }
    }

    private void SerializeChildren(Node parent, string? @namespace, PrefixMap map)
    {
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            SerializeNode(child, @namespace, map);
        }
    }

    private void SerializeDoctype(DocumentType doctype)
    {
        _markup.Append("<!DOCTYPE ").Append(doctype.Name);
        if (doctype.PublicId.Length > 0)
        {
            _markup.Append(" PUBLIC \"").Append(doctype.PublicId).Append('"');
        }
        else if (doctype.SystemId.Length > 0)
        {
            _markup.Append(" SYSTEM");
        }

        if (doctype.SystemId.Length > 0)
        {
            _markup.Append(" \"").Append(doctype.SystemId).Append('"');
        }

        _markup.Append('>');
    }

    private void SerializeElement(Element node, string? @namespace, PrefixMap prefixMap)
    {
        _markup.Append('<');
        string qualifiedName;
        bool ignoreNamespaceDefinitionAttribute = false;
        var map = prefixMap.Copy();
        var localPrefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        string? localDefaultNamespace = RecordNamespaceInformation(node, map, localPrefixes);
        string? inheritedNs = @namespace;
        string? ns = node.NamespaceURI;
        if (inheritedNs == ns)
        {
            if (localDefaultNamespace is not null)
            {
                ignoreNamespaceDefinitionAttribute = true;
            }

            qualifiedName = ns == XmlNamespace ? "xml:" + node.LocalName : node.LocalName;
            _markup.Append(qualifiedName);
        }
        else
        {
            string? prefix = node.Prefix;
            string? candidatePrefix = map.Preferred(prefix, ns);
            if (prefix == "xmlns")
            {
                candidatePrefix = prefix;
            }

            if (candidatePrefix is not null)
            {
                qualifiedName = candidatePrefix + ":" + node.LocalName;
                if (localDefaultNamespace is not null && localDefaultNamespace != XmlNamespace)
                {
                    inheritedNs = localDefaultNamespace.Length == 0 ? null : localDefaultNamespace;
                }

                _markup.Append(qualifiedName);
            }
            else if (prefix is not null)
            {
                if (localPrefixes.ContainsKey(prefix))
                {
                    prefix = GeneratePrefix(map, ns);
                }
                else
                {
                    map.Add(ns, prefix);
                }

                qualifiedName = prefix + ":" + node.LocalName;
                _markup.Append(qualifiedName).Append(" xmlns:").Append(prefix).Append("=\"");
                AppendEscapedAttributeValue(ns);
                _markup.Append('"');
                if (localDefaultNamespace is not null)
                {
                    inheritedNs = localDefaultNamespace.Length == 0 ? null : localDefaultNamespace;
                }
            }
            else if (localDefaultNamespace is null || localDefaultNamespace != (ns ?? ""))
            {
                ignoreNamespaceDefinitionAttribute = true;
                qualifiedName = node.LocalName;
                inheritedNs = ns;
                _markup.Append(qualifiedName).Append(" xmlns=\"");
                AppendEscapedAttributeValue(ns);
                _markup.Append('"');
            }
            else
            {
                qualifiedName = node.LocalName;
                inheritedNs = ns;
                _markup.Append(qualifiedName);
            }
        }

        SerializeAttributes(node, map, localPrefixes, ignoreNamespaceDefinitionAttribute);
        bool html = ns == Element.HtmlNamespace;
        if (node.FirstChild is null && html && IsVoid(node.LocalName))
        {
            _markup.Append(" />");
            return;
        }

        if (node.FirstChild is null && !html)
        {
            _markup.Append("/>");
            return;
        }

        _markup.Append('>');
        if (html && node is HtmlTemplateElement template)
        {
            SerializeChildren(template.Content, inheritedNs, map);
        }
        else
        {
            SerializeChildren(node, inheritedNs, map);
        }

        _markup.Append("</").Append(qualifiedName).Append('>');
    }

    // DOM Parsing §5.2.1.1.1 recording the namespace information.
    private static string? RecordNamespaceInformation(Element element, PrefixMap map, Dictionary<string, string> localPrefixes)
    {
        string? defaultNamespaceAttrValue = null;
        foreach (var attr in element.Attributes)
        {
            if (IsUnnamespacedDefaultDeclaration(attr))
            {
                defaultNamespaceAttrValue = attr.Value;
                continue;
            }

            if (attr.Namespace != XmlnsNamespace)
            {
                continue;
            }

            if (attr.Prefix is null)
            {
                defaultNamespaceAttrValue = attr.Value;
                continue;
            }

            string prefixDefinition = attr.LocalName;
            string? namespaceDefinition = attr.Value;
            if (namespaceDefinition == XmlNamespace)
            {
                continue;
            }

            if (namespaceDefinition.Length == 0)
            {
                namespaceDefinition = null;
            }

            if (map.Contains(namespaceDefinition, prefixDefinition))
            {
                continue;
            }

            map.Add(namespaceDefinition, prefixDefinition);
            localPrefixes[prefixDefinition] = namespaceDefinition ?? "";
        }

        return defaultNamespaceAttrValue;
    }

    // DOM Parsing §5.2.1.1.3 the XML serialization of the attributes.
    private void SerializeAttributes(Element element, PrefixMap map, Dictionary<string, string> localPrefixes, bool ignoreNamespaceDefinitionAttribute)
    {
        foreach (var attr in element.Attributes)
        {
            string? attributeNamespace = string.IsNullOrEmpty(attr.Namespace) ? null : attr.Namespace;
            if (ignoreNamespaceDefinitionAttribute && IsUnnamespacedDefaultDeclaration(attr))
            {
                continue;
            }

            string? candidatePrefix = null;
            if (attributeNamespace is not null)
            {
                string? prefix = attr.Prefix;
                candidatePrefix = map.Preferred(prefix, attributeNamespace);
                if (attributeNamespace == XmlnsNamespace)
                {
                    if (attr.Value == XmlNamespace
                        || (prefix is null && ignoreNamespaceDefinitionAttribute)
                        || (prefix is not null
                            && (!localPrefixes.TryGetValue(attr.LocalName, out var local) || local != attr.Value)
                            && map.Contains(attr.Value.Length == 0 ? null : attr.Value, attr.LocalName)))
                    {
                        continue;
                    }

                    if (prefix == "xmlns")
                    {
                        candidatePrefix = "xmlns";
                    }
                }
                else if (candidatePrefix is null)
                {
                    // Browsers also replace a prefix that an ancestor binds to
                    // another namespace, which the spec text does not check.
                    candidatePrefix = prefix is not null && !localPrefixes.ContainsKey(prefix) && map.NamespaceOf(prefix) is null
                        ? prefix
                        : GeneratePrefix(map, attributeNamespace);
                    if (candidatePrefix == prefix)
                    {
                        map.Add(attributeNamespace, candidatePrefix);
                    }

                    localPrefixes[candidatePrefix] = attributeNamespace;
                    _markup.Append(" xmlns:").Append(candidatePrefix).Append("=\"");
                    AppendEscapedAttributeValue(attributeNamespace);
                    _markup.Append('"');
                }
            }

            _markup.Append(' ');
            if (candidatePrefix is not null)
            {
                _markup.Append(candidatePrefix).Append(':');
            }

            _markup.Append(attr.LocalName).Append("=\"");
            AppendEscapedAttributeValue(attr.Value);
            _markup.Append('"');
        }
    }

    // An attribute named "xmlns" without a namespace, as setAttribute makes
    // it, declares the default namespace for browsers, as one in the XMLNS
    // namespace does.
    private static bool IsUnnamespacedDefaultDeclaration(AttrNode attr) =>
        attr.Prefix is null && string.IsNullOrEmpty(attr.Namespace) && attr.LocalName == "xmlns";

    // DOM Parsing §5.2.1.1.4: "generate a prefix" adds the prefix to the map.
    private string GeneratePrefix(PrefixMap map, string? newNamespace)
    {
        string generated = "ns" + _prefixIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _prefixIndex++;
        map.Add(newNamespace, generated);
        return generated;
    }

    private void AppendEscapedText(string data)
    {
        foreach (char c in data)
        {
            switch (c)
            {
                case '&':
                    _markup.Append("&amp;");
                    break;
                case '<':
                    _markup.Append("&lt;");
                    break;
                case '>':
                    _markup.Append("&gt;");
                    break;
                default:
                    _markup.Append(c);
                    break;
            }
        }
    }

    private void AppendEscapedAttributeValue(string? value)
    {
        if (value is null)
        {
            return;
        }

        foreach (char c in value)
        {
            switch (c)
            {
                case '&':
                    _markup.Append("&amp;");
                    break;
                case '"':
                    _markup.Append("&quot;");
                    break;
                case '<':
                    _markup.Append("&lt;");
                    break;
                case '\t':
                    _markup.Append("&#9;");
                    break;
                case '\n':
                    _markup.Append("&#xA;");
                    break;
                case '\r':
                    _markup.Append("&#xD;");
                    break;
                default:
                    _markup.Append(c);
                    break;
            }
        }
    }

    private static bool IsVoid(string localName) => localName is "area" or "base" or "basefont" or "bgsound" or "br"
        or "col" or "embed" or "frame" or "hr" or "img" or "input" or "keygen" or "link" or "menuitem"
        or "meta" or "param" or "source" or "track" or "wbr";

    /// <summary>DOM Parsing §5.2.1.1.2 namespace prefix map: each namespace
    /// maps to its prefixes, the most recent last. The empty string is the
    /// key of the null namespace.</summary>
    private sealed class PrefixMap
    {
        private readonly Dictionary<string, List<string>> _prefixes;

        // The namespace each prefix was most recently added for.
        private readonly Dictionary<string, string> _bindings;

        public PrefixMap()
        {
            _prefixes = new(StringComparer.Ordinal);
            _bindings = new(StringComparer.Ordinal);
        }

        private PrefixMap(Dictionary<string, List<string>> prefixes, Dictionary<string, string> bindings)
        {
            _prefixes = prefixes;
            _bindings = bindings;
        }

        public PrefixMap Copy()
        {
            var copy = new Dictionary<string, List<string>>(_prefixes.Count, StringComparer.Ordinal);
            foreach (var (key, value) in _prefixes)
            {
                copy[key] = [.. value];
            }

            return new PrefixMap(copy, new Dictionary<string, string>(_bindings, StringComparer.Ordinal));
        }

        /// <summary>The namespace that <paramref name="prefix"/> was last added
        /// for, the empty string for the null namespace, or null when it was
        /// never added.</summary>
        public string? NamespaceOf(string prefix) => _bindings.GetValueOrDefault(prefix);

        public void Add(string? @namespace, string prefix)
        {
            _bindings[prefix] = @namespace ?? "";
            if (_prefixes.TryGetValue(@namespace ?? "", out var candidates))
            {
                candidates.Add(prefix);
            }
            else
            {
                _prefixes[@namespace ?? ""] = [prefix];
            }
        }

        public bool Contains(string? @namespace, string prefix) =>
            _prefixes.TryGetValue(@namespace ?? "", out var candidates) && candidates.Contains(prefix);

        // Retrieve a preferred prefix string.
        public string? Preferred(string? preferredPrefix, string? @namespace)
        {
            if (!_prefixes.TryGetValue(@namespace ?? "", out var candidates))
            {
                return null;
            }

            if (preferredPrefix is not null && candidates.Contains(preferredPrefix))
            {
                return preferredPrefix;
            }

            return candidates[^1];
        }
    }
}
