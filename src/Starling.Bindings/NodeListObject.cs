using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal sealed class NodeListObject(JsRealm realm, JsObject? prototype, Func<IReadOnlyList<Node>> source) : IndexedNodeCollection<Node>(realm, prototype, source);
