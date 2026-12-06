// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>The DOM changes of one editing operation, recorded so the undo history can revert
/// and reapply them. Every change goes through ordinary DOM methods, so mutation observers and
/// live ranges see it.</summary>
internal sealed class EditTransaction(string inputType, SelectionSnapshot before)
{
    private readonly List<Step> _steps = [];

    public string InputType { get; } = inputType;

    public SelectionSnapshot Before { get; } = before;

    public SelectionSnapshot After { get; set; } = before;

    public bool IsEmpty => _steps.Count == 0;

    public void InsertText(CharacterData node, int offset, string text)
    {
        if (text.Length > 0)
        {
            ReplaceText(node, offset, 0, text);
        }
    }

    public void DeleteText(CharacterData node, int offset, int count)
    {
        if (count > 0)
        {
            ReplaceText(node, offset, count, string.Empty);
        }
    }

    public void ReplaceText(CharacterData node, int offset, int count, string text)
    {
        var removed = node.Data.Substring(offset, count);
        if (removed == text)
        {
            return;
        }

        node.ReplaceData((uint)offset, (uint)count, text);
        _steps.Add(new Step.TextReplaced(node, offset, removed, text));
    }

    public void Insert(Node parent, Node node, Node? before)
    {
        if (node.ParentNode is not null)
        {
            Remove(node);
        }

        parent.InsertBefore(node, before);
        _steps.Add(new Step.NodeInserted(parent, node, node.NextSibling));
    }

    public void Remove(Node node)
    {
        var parent = node.ParentNode!;
        var next = node.NextSibling;
        parent.RemoveChild(node);
        _steps.Add(new Step.NodeRemoved(parent, node, next));
    }

    /// <summary>DOM §4.11 splitText, recorded as a text deletion and a node insertion so live
    /// ranges follow the split.</summary>
    public Text SplitText(Text text, int offset)
    {
        var removed = text.Data[offset..];
        var created = text.SplitText((uint)offset);
        _steps.Add(new Step.TextReplaced(text, offset, removed, string.Empty));
        if (created.ParentNode is { } parent)
        {
            _steps.Add(new Step.NodeInserted(parent, created, created.NextSibling));
        }

        return created;
    }

    /// <summary>Adds the steps of a later transaction, as consecutive typing does.</summary>
    public void Append(EditTransaction later)
    {
        _steps.AddRange(later._steps);
        After = later.After;
    }

    /// <summary>Reverts the steps, last first. False, with the DOM partly reverted, when the DOM
    /// no longer matches what a step recorded.</summary>
    public bool Revert()
    {
        for (var i = _steps.Count - 1; i >= 0; i--)
        {
            if (!_steps[i].Revert())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Applies the steps again, first first. False when the DOM no longer matches.</summary>
    public bool Reapply()
    {
        foreach (var step in _steps)
        {
            if (!step.Reapply())
            {
                return false;
            }
        }

        return true;
    }

    private abstract record Step
    {
        public abstract bool Revert();

        public abstract bool Reapply();

        public sealed record TextReplaced(CharacterData Node, int Offset, string Removed, string Inserted) : Step
        {
            public override bool Revert() => Swap(Inserted, Removed);

            public override bool Reapply() => Swap(Removed, Inserted);

            private bool Swap(string expected, string replacement)
            {
                if (Offset + expected.Length > Node.Length || string.CompareOrdinal(Node.Data, Offset, expected, 0, expected.Length) != 0)
                {
                    return false;
                }

                Node.ReplaceData((uint)Offset, (uint)expected.Length, replacement);
                return true;
            }
        }

        public sealed record NodeInserted(Node Parent, Node Node, Node? Next) : Step
        {
            public override bool Revert()
            {
                if (!ReferenceEquals(Node.ParentNode, Parent))
                {
                    return false;
                }

                Parent.RemoveChild(Node);
                return true;
            }

            public override bool Reapply()
            {
                if (Node.ParentNode is not null || (Next is not null && !ReferenceEquals(Next.ParentNode, Parent)))
                {
                    return false;
                }

                Parent.InsertBefore(Node, Next);
                return true;
            }
        }

        public sealed record NodeRemoved(Node Parent, Node Node, Node? Next) : Step
        {
            public override bool Revert()
            {
                if (Node.ParentNode is not null || (Next is not null && !ReferenceEquals(Next.ParentNode, Parent)))
                {
                    return false;
                }

                Parent.InsertBefore(Node, Next);
                return true;
            }

            public override bool Reapply()
            {
                if (!ReferenceEquals(Node.ParentNode, Parent))
                {
                    return false;
                }

                Parent.RemoveChild(Node);
                return true;
            }
        }
    }
}

/// <summary>A selection's anchor and focus, kept to restore it after undo and redo.</summary>
internal readonly record struct SelectionSnapshot(DomPoint Anchor, DomPoint Focus)
{
    public static SelectionSnapshot? Of(DomSelection selection) =>
        selection.AnchorNode is { } anchor && selection.FocusNode is { } focus
            ? new SelectionSnapshot(new DomPoint(anchor, selection.AnchorOffset), new DomPoint(focus, selection.FocusOffset))
            : null;

    public static SelectionSnapshot Collapsed(DomPoint point) => new(point, point);

    /// <summary>Applies the snapshot when both points still lie in the document.</summary>
    public void Restore(DomSelection selection)
    {
        if (!Anchor.Node.IsConnectedToDocument || !Focus.Node.IsConnectedToDocument
            || Anchor.Offset > DomRange.NodeLength(Anchor.Node) || Focus.Offset > DomRange.NodeLength(Focus.Node))
        {
            return;
        }

        selection.SetBaseAndExtent(Anchor.Node, Anchor.Offset, Focus.Node, Focus.Offset);
    }
}
