// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Ast;

/// <summary>
/// Loops over the tree's child lists without allocating. A <c>foreach</c> over an
/// <see cref="IReadOnlyList{T}"/> boxes the list's enumerator, and the parser and
/// compiler walk every list of every node.
/// </summary>
internal static class NodeLists
{
    public static Items<T> Each<T>(IReadOnlyList<T> list) => new(list);

    // Their own enumerators already allocate nothing.
    public static List<T> Each<T>(List<T> list) => list;

    public static T[] Each<T>(T[] array) => array;

    public readonly struct Items<T>(IReadOnlyList<T> list)
    {
        public Enumerator GetEnumerator() => new(list);

        public struct Enumerator(IReadOnlyList<T> list)
        {
            private int _index = -1;

            public readonly T Current => list[_index];

            public bool MoveNext() => ++_index < list.Count;
        }
    }
}
