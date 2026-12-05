// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public class DomNodeList(Func<IReadOnlyList<Node>> source)
{
    protected DomNodeList()
        : this(static () => [])
    {
    }

    public virtual IReadOnlyList<Node> Items => source();

    public virtual int Length => Items.Count;

    public virtual Node? Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? items[index] : null;
    }
}
