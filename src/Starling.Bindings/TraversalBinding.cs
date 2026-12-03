using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class TraversalBindings
{
    private static readonly ConditionalWeakTable<Traversal, JsValueBox> Filters = new();

    private static partial JsValue TreeWalkerFilter(JsRealm realm, TreeWalker self, JsObject wrapper) => ReadFilter(self);
    private static partial JsValue NodeIteratorFilter(JsRealm realm, NodeIterator self, JsObject wrapper) => ReadFilter(self);
    private static JsValue ReadFilter(Traversal self) => Filters.TryGetValue(self, out var filter) ? filter.Value : JsValue.Null;

    private static partial JsValue DocumentCreateTreeWalker(JsRealm realm, Document self, JsValue[] args) =>
        Create(realm, args, static (root, mask, filter) => new TreeWalker(root, mask, filter));
    private static partial JsValue DocumentCreateNodeIterator(JsRealm realm, Document self, JsValue[] args) =>
        Create(realm, args, static (root, mask, filter) => new NodeIterator(root, mask, filter));

    private static JsValue Create(JsRealm realm, JsValue[] args, Func<Node, uint, Func<Node, FilterResult>?, Traversal> create)
    {
        var root = IdlMarshal.ToInterface<Node>(realm, IdlMarshal.Argument(args, 0), "Node");
        var mask = IdlMarshal.Argument(args, 1);
        var filter = IdlMarshal.Argument(args, 2);
        var traversal = create(root, mask.IsUndefined ? uint.MaxValue : AbstractOperations.ToUint32(realm, mask),
            filter.IsNullish ? null : node => Invoke(realm, filter, node));
        if (!filter.IsNullish)
        {
            Filters.Add(traversal, new(filter));
        }
        return IdlInterfaces.Wrap(realm, traversal);
    }

    private static FilterResult Invoke(JsRealm realm, JsValue filter, Node node)
    {
        var vm = realm.ActiveVm ?? new JsVm(WindowBinding.RuntimeForRealm(realm) ?? throw new InvalidOperationException("No runtime for realm"));
        if (!filter.IsObject)
        {
            return FilterResult.Accept;
        }
        var callable = AbstractOperations.IsCallable(filter);
        var fn = callable ? filter : AbstractOperations.Get(vm, filter.AsObject, "acceptNode", filter);
        var result = AbstractOperations.Call(vm, fn, callable ? JsValue.Undefined : filter, [JsValue.Object(DomWrappers.Wrap(realm, node))]);
        return (uint)JsValue.ToNumber(result) switch
        {
            1 => FilterResult.Accept,
            2 => FilterResult.Reject,
            _ => FilterResult.Skip
        };
    }

    internal static void InstallNodeFilter(JsRealm realm)
    {
        var nfCtor = new JsNativeFunction(realm, "NodeFilter", 0, (_, _) => JsValue.Undefined, isConstructor: false);
        void DefConst(string name, uint val) =>
            nfCtor.DefineOwnProperty(name,
                PropertyDescriptor.Data(JsValue.Number(val), writable: false, enumerable: true, configurable: false));

        // Filter result constants
        DefConst("FILTER_ACCEPT", 1);
        DefConst("FILTER_REJECT", 2);
        DefConst("FILTER_SKIP", 3);

        // whatToShow bitmask constants
        DefConst("SHOW_ALL", 0xFFFF_FFFF);
        DefConst("SHOW_ELEMENT", 0x1);
        DefConst("SHOW_ATTRIBUTE", 0x2);
        DefConst("SHOW_TEXT", 0x4);
        DefConst("SHOW_CDATA_SECTION", 0x8);
        DefConst("SHOW_ENTITY_REFERENCE", 0x10);
        DefConst("SHOW_ENTITY", 0x20);
        DefConst("SHOW_PROCESSING_INSTRUCTION", 0x40);
        DefConst("SHOW_COMMENT", 0x80);
        DefConst("SHOW_DOCUMENT", 0x100);
        DefConst("SHOW_DOCUMENT_TYPE", 0x200);
        DefConst("SHOW_DOCUMENT_FRAGMENT", 0x400);
        DefConst("SHOW_NOTATION", 0x800);

        realm.GlobalObject.DefineOwnProperty("NodeFilter",
            PropertyDescriptor.Data(JsValue.Object(nfCtor), writable: true, enumerable: false, configurable: true));
    }
}
