// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public enum FilterResult
{
    Unset = 0,
    Accept = 1,
    Reject = 2,
    Skip = 3,
}

public abstract class Traversal
{
    private readonly Func<Node, FilterResult>? _filter;
    private bool _active;

    private protected Traversal(Node root, uint whatToShow, Func<Node, FilterResult>? filter)
    {
        Root = root;
        WhatToShow = whatToShow;
        _filter = filter;
    }

    public Node Root
    {
        get;
    }
    public uint WhatToShow
    {
        get;
    }

    private protected FilterResult ApplyFilter(Node node)
    {
        if ((WhatToShow & (1u << ((int)node.Kind - 1))) == 0)
        {
            return FilterResult.Skip;
        }
        if (_filter is null)
        {
            return FilterResult.Accept;
        }
        if (_active)
        {
            throw DomException.Create("InvalidStateError", "NodeFilter is already active");
        }

        _active = true;
        try
        {
            return _filter(node);
        }
        finally
        {
            _active = false;
        }
    }
}
