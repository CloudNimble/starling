// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

public sealed class DomNodeList(Func<IReadOnlyList<Node>> source)
{
    public IReadOnlyList<Node> Items => source();
    public int Length => Items.Count;

    public Node? Item(int index)
    {
        var items = Items;
        return (uint)index < (uint)items.Count ? items[index] : null;
    }
}
