// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// HTML §4.13 custom elements: <c>window.customElements</c>, the HTML element
/// constructor steps, upgrades and the custom element reactions. Customized
/// built-in elements, form-associated custom elements and scoped registries
/// are not supported: <c>define</c> with <c>extends</c> throws
/// "NotSupportedError".
/// </summary>
internal static class CustomElementsBinding
{
    private static readonly ConditionalWeakTable<JsRealm, CustomElementRegistry> Registries = new();

    public static void Install(JsRuntime runtime, Document document)
    {
        var realm = runtime.Realm;
        if (Registries.TryGetValue(realm, out var existing))
        {
            existing.Attach(document);
            return;
        }

        var registry = new CustomElementRegistry(runtime, document);
        Registries.Add(realm, registry);

        var proto = new JsObject(realm.ObjectPrototype);
        var ctor = new JsNativeFunction(realm, "CustomElementRegistry", 0, (_, _) =>
            throw new JsThrow(realm.NewTypeError("Illegal constructor")), isConstructor: false);
        ctor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(proto), writable: false, enumerable: false, configurable: false));
        proto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        realm.GlobalObject.DefineOwnProperty("CustomElementRegistry",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));

        var instance = new JsObject(proto);
        CustomElementRegistry Receiver(JsValue thisV) =>
            thisV.IsObject && ReferenceEquals(thisV.AsObject, instance)
                ? registry
                : throw new JsThrow(realm.NewTypeError("Illegal invocation"));

        EventTargetBinding.DefineMethod(realm, proto, "define", (thisV, args) =>
        {
            var self = Receiver(thisV);
            self.Define(
                IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 0)),
                IdlMarshal.Argument(args, 1),
                IdlMarshal.Argument(args, 2));
            return JsValue.Undefined;
        }, length: 2);
        EventTargetBinding.DefineMethod(realm, proto, "get", (thisV, args) =>
            Receiver(thisV).Get(IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 0))), length: 1);
        EventTargetBinding.DefineMethod(realm, proto, "getName", (thisV, args) =>
            Receiver(thisV).GetName(IdlMarshal.Argument(args, 0)), length: 1);
        EventTargetBinding.DefineMethod(realm, proto, "whenDefined", (thisV, args) =>
            Receiver(thisV).WhenDefined(IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 0))), length: 1);
        EventTargetBinding.DefineMethod(realm, proto, "upgrade", (thisV, args) =>
        {
            var self = Receiver(thisV);
            self.Upgrade(DomWrappers.UnwrapNode(IdlMarshal.Argument(args, 0))
                ?? throw new JsThrow(realm.NewTypeError("Failed to execute 'upgrade': parameter 1 is not of type 'Node'.")));
            return JsValue.Undefined;
        }, length: 1);

        realm.GlobalObject.DefineOwnProperty("customElements",
            PropertyDescriptor.Data(JsValue.Object(instance), writable: true, enumerable: true, configurable: true));
    }

    /// <summary>The HTML element constructor steps (HTML §3.2.3) of the
    /// interface object <paramref name="activeFunction"/>. A native constructor
    /// receives NewTarget as its receiver.</summary>
    internal static JsValue ConstructHtmlElement(JsRealm realm, JsObject activeFunction, JsValue thisV)
    {
        if (!AbstractOperations.IsNativeConstruct(thisV)
            || ReferenceEquals(thisV.AsObject, activeFunction)
            || !Registries.TryGetValue(realm, out var registry)
            || registry.ByConstructor(thisV.AsObject) is not { } definition)
        {
            throw new JsThrow(realm.NewTypeError("Illegal constructor"));
        }

        // Autonomous custom elements must extend HTMLElement itself.
        if (!ReferenceEquals(activeFunction, realm.HtmlElementConstructor))
        {
            throw new JsThrow(realm.NewTypeError("Illegal constructor"));
        }

        return registry.ConstructElement(definition, thisV.AsObject);
    }

    /// <summary>document.createElement and createElementNS: "create an element"
    /// with the synchronous custom elements flag set. Returns null when no
    /// definition applies, so the caller keeps <paramref name="created"/>.</summary>
    internal static JsValue? CreateDefinedElement(JsRealm realm, Document document, Element created)
    {
        if (created.CustomElementState != CustomElementState.Undefined
            || !Registries.TryGetValue(realm, out var registry)
            || !ReferenceEquals(document.CustomElementHost, registry)
            || registry.Lookup(created.Namespace, created.LocalName) is not { } definition)
        {
            return null;
        }

        return registry.CreateSynchronously(definition, document, created);
    }

    /// <summary>Runs <paramref name="action"/> with an empty custom element
    /// reactions stack, as a script that runs inside a DOM operation would:
    /// its own DOM calls run their reactions when they return.</summary>
    internal static void RunIsolated(JsRealm realm, Action action)
    {
        if (!Registries.TryGetValue(realm, out var registry))
        {
            action();
            return;
        }

        registry.RunIsolated(action);
    }
}

internal sealed class CustomElementDefinition(string name, JsObject constructor)
{
    public string Name { get; } = name;

    public string LocalName => Name;

    public JsObject Constructor { get; } = constructor;

    public HashSet<string> ObservedAttributes { get; } = new(StringComparer.Ordinal);

    public JsValue ConnectedCallback { get; set; } = JsValue.Undefined;

    public JsValue DisconnectedCallback { get; set; } = JsValue.Undefined;

    public JsValue AdoptedCallback { get; set; } = JsValue.Undefined;

    public JsValue ConnectedMoveCallback { get; set; } = JsValue.Undefined;

    public JsValue AttributeChangedCallback { get; set; } = JsValue.Undefined;

    /// <summary>Elements being upgraded, innermost last. A null entry is the
    /// "already constructed" marker.</summary>
    public List<Element?> ConstructionStack { get; } = new();
}

internal sealed class CustomElementRegistry : ICustomElementHost
{
    private readonly JsRuntime _runtime;
    private readonly JsRealm _realm;
    private Document _document;
    private readonly Dictionary<string, CustomElementDefinition> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<JsObject, CustomElementDefinition> _byConstructor = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, JsPromise> _whenDefined = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<Element, ElementReactions> _reactions = new();
    private bool _definitionRunning;

    // The custom element reactions stack. Nested DOM operations share the open
    // element queue; the outermost scope invokes it.
    private int _scopeDepth;
    private List<Element>? _queue;
    private List<Element>? _backupQueue;

    public CustomElementRegistry(JsRuntime runtime, Document document)
    {
        _runtime = runtime;
        _realm = runtime.Realm;
        _document = document;
        document.CustomElementHost = this;
    }

    public bool HasDefinitions => _byName.Count > 0;

    public void Attach(Document document)
    {
        if (ReferenceEquals(_document.CustomElementHost, this))
        {
            _document.CustomElementHost = null;
        }

        _document = document;
        document.CustomElementHost = this;
    }

    private JsVm Vm => _realm.ActiveVm ?? new JsVm(_runtime);

    public CustomElementDefinition? ByConstructor(JsObject constructor) =>
        _byConstructor.GetValueOrDefault(constructor);

    public CustomElementDefinition? Lookup(string @namespace, string localName) =>
        @namespace == Element.HtmlNamespace ? _byName.GetValueOrDefault(localName) : null;

    // ---- CustomElementRegistry members -----------------------------------

    public void Define(string name, JsValue constructor, JsValue options)
    {
        if (!AbstractOperations.IsConstructor(constructor))
        {
            throw new JsThrow(_realm.NewTypeError("Failed to execute 'define': parameter 2 is not a constructor."));
        }

        if (!CustomElementNames.IsValid(name))
        {
            throw DomExceptionBinding.Throw(_realm, "SyntaxError", $"'{name}' is not a valid custom element name.");
        }

        if (_byName.ContainsKey(name))
        {
            throw DomExceptionBinding.Throw(_realm, "NotSupportedError", $"'{name}' has already been defined as a custom element.");
        }

        var ctor = constructor.AsObject;
        if (_byConstructor.ContainsKey(ctor))
        {
            throw DomExceptionBinding.Throw(_realm, "NotSupportedError", "This constructor has already been used with this registry.");
        }

        var vm = Vm;
        if (options.IsObject && !AbstractOperations.Get(vm, options.AsObject, "extends").IsUndefined)
        {
            throw DomExceptionBinding.Throw(_realm, "NotSupportedError", "Customized built-in elements are not supported.");
        }

        if (_definitionRunning)
        {
            throw DomExceptionBinding.Throw(_realm, "NotSupportedError", "A custom element definition is already running.");
        }

        var definition = new CustomElementDefinition(name, ctor);
        _definitionRunning = true;
        try
        {
            var prototype = AbstractOperations.Get(vm, ctor, "prototype");
            if (!prototype.IsObject)
            {
                throw new JsThrow(_realm.NewTypeError("The custom element constructor's prototype is not an object."));
            }

            definition.ConnectedCallback = LifecycleCallback(vm, prototype.AsObject, "connectedCallback");
            definition.DisconnectedCallback = LifecycleCallback(vm, prototype.AsObject, "disconnectedCallback");
            definition.AdoptedCallback = LifecycleCallback(vm, prototype.AsObject, "adoptedCallback");
            definition.ConnectedMoveCallback = LifecycleCallback(vm, prototype.AsObject, "connectedMoveCallback");
            definition.AttributeChangedCallback = LifecycleCallback(vm, prototype.AsObject, "attributeChangedCallback");
            if (!definition.AttributeChangedCallback.IsUndefined)
            {
                var observed = AbstractOperations.Get(vm, ctor, "observedAttributes");
                if (!observed.IsUndefined)
                {
                    foreach (var attribute in StringSequence(vm, observed))
                    {
                        definition.ObservedAttributes.Add(attribute);
                    }
                }
            }
        }
        finally
        {
            _definitionRunning = false;
        }

        _byName.Add(name, definition);
        _byConstructor.Add(ctor, definition);

        using (new CustomElementReactionScope(_document))
        {
            foreach (var node in _document.ShadowIncludingDescendants())
            {
                if (node is Element { CustomElementState: CustomElementState.Undefined } element
                    && element.Namespace == Element.HtmlNamespace
                    && element.LocalName == definition.LocalName)
                {
                    EnqueueReaction(element, new Reaction.Upgrade(definition));
                }
            }
        }

        if (_whenDefined.Remove(name, out var promise))
        {
            PromiseCtor.Resolve(_realm, promise, JsValue.Object(ctor));
        }
    }

    public JsValue Get(string name) =>
        _byName.TryGetValue(name, out var definition) ? JsValue.Object(definition.Constructor) : JsValue.Undefined;

    public JsValue GetName(JsValue constructor)
    {
        if (!AbstractOperations.IsCallable(constructor))
        {
            throw new JsThrow(_realm.NewTypeError("Failed to execute 'getName': parameter 1 is not a function."));
        }

        return _byConstructor.TryGetValue(constructor.AsObject, out var definition)
            ? JsValue.String(definition.Name)
            : JsValue.Null;
    }

    public JsValue WhenDefined(string name)
    {
        if (!CustomElementNames.IsValid(name))
        {
            var rejected = new JsPromise(_realm.PromisePrototype);
            PromiseCtor.Reject(_realm, rejected,
                DomExceptionBinding.Make(_realm, "SyntaxError", $"'{name}' is not a valid custom element name."));
            return JsValue.Object(rejected);
        }

        if (_byName.TryGetValue(name, out var definition))
        {
            var resolved = new JsPromise(_realm.PromisePrototype);
            PromiseCtor.Resolve(_realm, resolved, JsValue.Object(definition.Constructor));
            return JsValue.Object(resolved);
        }

        if (!_whenDefined.TryGetValue(name, out var pending))
        {
            pending = new JsPromise(_realm.PromisePrototype);
            _whenDefined.Add(name, pending);
        }

        return JsValue.Object(pending);
    }

    public void Upgrade(Node root)
    {
        using var scope = new CustomElementReactionScope(root);
        if (root is Element { CustomElementState: CustomElementState.Undefined } rootElement)
        {
            TryToUpgrade(rootElement);
        }

        foreach (var node in root.ShadowIncludingDescendants())
        {
            if (node is Element { CustomElementState: CustomElementState.Undefined } element)
            {
                TryToUpgrade(element);
            }
        }
    }

    private JsValue LifecycleCallback(JsVm vm, JsObject prototype, string name)
    {
        var callback = AbstractOperations.Get(vm, prototype, name);
        if (!callback.IsUndefined && !AbstractOperations.IsCallable(callback))
        {
            throw new JsThrow(_realm.NewTypeError($"The '{name}' property of the custom element prototype is not a function."));
        }

        return callback;
    }

    // Web IDL conversion to sequence<DOMString>.
    private List<string> StringSequence(JsVm vm, JsValue iterable)
    {
        if (!iterable.IsObject)
        {
            throw new JsThrow(_realm.NewTypeError("observedAttributes is not iterable."));
        }

        var result = new List<string>();
        var record = AbstractOperations.GetIterator(_realm, vm, iterable);
        while (AbstractOperations.IteratorStep(_realm, vm, ref record) is { } step)
        {
            result.Add(IdlMarshal.ToDomString(_realm, AbstractOperations.IteratorValue(vm, step)));
        }

        return result;
    }

    // ---- Element creation and upgrades ----------------------------------

    /// <summary>HTML element constructor steps 6 to 10 for a definition found
    /// from NewTarget.</summary>
    public JsValue ConstructElement(CustomElementDefinition definition, JsObject newTarget)
    {
        var prototypeValue = AbstractOperations.Get(Vm, newTarget, "prototype");
        var prototype = prototypeValue.IsObject
            ? prototypeValue.AsObject
            : (AbstractOperations.GetFunctionRealm(_realm, newTarget).HtmlElementPrototype ?? _realm.HtmlElementPrototype!);

        if (definition.ConstructionStack.Count == 0)
        {
            var created = _document.CreateElement(definition.LocalName);
            created.CustomElementState = CustomElementState.Custom;
            _reactions.GetOrCreateValue(created).Definition = definition;
            return JsValue.Object(DomWrappers.WrapWithProto(_realm, created, prototype));
        }

        if (definition.ConstructionStack[^1] is not { } element)
        {
            throw DomExceptionBinding.Throw(_realm, "InvalidStateError",
                "The custom element constructor called super() more than once.");
        }

        var wrapper = DomWrappers.Wrap(_realm, element);
        wrapper.SetPrototypeOf(prototype);
        definition.ConstructionStack[^1] = null;
        return JsValue.Object(wrapper);
    }

    /// <summary>"Create an element" with the synchronous custom elements flag
    /// set: run the constructor now, and fall back to a failed
    /// HTMLUnknownElement when it throws or breaks the conformance rules.</summary>
    public JsValue CreateSynchronously(CustomElementDefinition definition, Document document, Element created)
    {
        try
        {
            var result = AbstractOperations.Construct(Vm, JsValue.Object(definition.Constructor), []);
            if (DomWrappers.UnwrapElement(result) is not { } element || element.Namespace != Element.HtmlNamespace)
            {
                throw new JsThrow(_realm.NewTypeError("The custom element constructor did not return an HTMLElement."));
            }

            if (element.Attributes.Count > 0 || element.FirstChild is not null || element.ParentNode is not null
                || !ReferenceEquals(element.OwnerDocument, document) || element.LocalName != created.LocalName)
            {
                throw DomExceptionBinding.Throw(_realm, "NotSupportedError",
                    "The result of a custom element constructor must have no attributes, children or parent.");
            }

            return result;
        }
        catch (JsThrow ex)
        {
            Report(ex.Value);
            created.CustomElementState = CustomElementState.Failed;
            return JsValue.Object(DomWrappers.Wrap(_realm, created));
        }
    }

    private void TryToUpgrade(Element element)
    {
        if (Lookup(element.Namespace, element.LocalName) is { } definition)
        {
            EnqueueReaction(element, new Reaction.Upgrade(definition));
        }
    }

    // HTML §4.13.5 upgrade an element.
    private void RunUpgrade(Element element, CustomElementDefinition definition)
    {
        if (element.CustomElementState is not (CustomElementState.Undefined or CustomElementState.Uncustomized))
        {
            return;
        }

        var data = _reactions.GetOrCreateValue(element);
        data.Definition = definition;
        element.CustomElementState = CustomElementState.Failed;
        foreach (var attribute in element.Attributes.ToArray())
        {
            EnqueueCallback(element, definition.AttributeChangedCallback, definition, attribute.LocalName,
                JsValue.Null, JsValue.String(attribute.Value), attribute.Namespace);
        }

        if (element.IsConnectedToDocument)
        {
            EnqueueCallback(element, definition.ConnectedCallback);
        }

        definition.ConstructionStack.Add(element);
        try
        {
            element.CustomElementState = CustomElementState.Precustomized;
            var result = AbstractOperations.Construct(Vm, JsValue.Object(definition.Constructor), []);
            if (!result.IsObject || !ReferenceEquals(result.AsObject, DomWrappers.Wrap(_realm, element)))
            {
                throw new JsThrow(_realm.NewTypeError("The custom element constructor did not return the element being upgraded."));
            }
        }
        catch
        {
            element.CustomElementState = CustomElementState.Failed;
            data.Definition = null;
            data.Queue.Clear();
            throw;
        }
        finally
        {
            definition.ConstructionStack.RemoveAt(definition.ConstructionStack.Count - 1);
        }

        element.CustomElementState = CustomElementState.Custom;
    }

    // ---- Reactions ------------------------------------------------------

    public void EnterReactionScope() => _scopeDepth++;

    public void LeaveReactionScope()
    {
        if (--_scopeDepth > 0 || _queue is not { } queue)
        {
            return;
        }

        _queue = null;
        Invoke(queue);
    }

    public void RunIsolated(Action action)
    {
        var (depth, queue) = (_scopeDepth, _queue);
        (_scopeDepth, _queue) = (0, null);
        try
        {
            action();
        }
        finally
        {
            (_scopeDepth, _queue) = (depth, queue);
        }
    }

    public void Connected(Element element)
    {
        if (element.CustomElementState == CustomElementState.Custom)
        {
            EnqueueCallback(element, DefinitionOf(element)?.ConnectedCallback ?? JsValue.Undefined);
        }
        else
        {
            TryToUpgrade(element);
        }
    }

    public void Disconnected(Element element) =>
        EnqueueCallback(element, DefinitionOf(element)?.DisconnectedCallback ?? JsValue.Undefined);

    public void Adopted(Element element, Document oldDocument, Document newDocument) =>
        EnqueueCallback(element, DefinitionOf(element)?.AdoptedCallback ?? JsValue.Undefined,
            JsValue.Object(DomWrappers.Wrap(_realm, oldDocument)), JsValue.Object(DomWrappers.Wrap(_realm, newDocument)));

    public void AttributeChanged(Element element, AttrNode attribute, string? oldValue, string? newValue)
    {
        if (DefinitionOf(element) is { } definition)
        {
            EnqueueCallback(element, definition.AttributeChangedCallback, definition, attribute.LocalName,
                oldValue is null ? JsValue.Null : JsValue.String(oldValue),
                newValue is null ? JsValue.Null : JsValue.String(newValue),
                attribute.Namespace);
        }
    }

    public void Cloned(Element clone) => TryToUpgrade(clone);

    // HTML "enqueue a custom element callback reaction" for connectedMoveCallback:
    // without one, the element gets disconnectedCallback then connectedCallback.
    public void Moved(Element element)
    {
        if (DefinitionOf(element) is not { } definition)
        {
            return;
        }

        if (!definition.ConnectedMoveCallback.IsUndefined)
        {
            EnqueueCallback(element, definition.ConnectedMoveCallback);
            return;
        }

        EnqueueCallback(element, definition.DisconnectedCallback);
        EnqueueCallback(element, definition.ConnectedCallback);
    }

    private CustomElementDefinition? DefinitionOf(Element element) =>
        _reactions.TryGetValue(element, out var data) ? data.Definition : null;

    private void EnqueueCallback(Element element, JsValue callback, params JsValue[] args)
    {
        if (!callback.IsUndefined)
        {
            EnqueueReaction(element, new Reaction.Callback(callback, args));
        }
    }

    private void EnqueueCallback(Element element, JsValue callback, CustomElementDefinition definition,
        string localName, JsValue oldValue, JsValue newValue, string? @namespace)
    {
        if (!callback.IsUndefined && definition.ObservedAttributes.Contains(localName))
        {
            EnqueueReaction(element, new Reaction.Callback(callback,
            [
                JsValue.String(localName), oldValue, newValue,
                string.IsNullOrEmpty(@namespace) ? JsValue.Null : JsValue.String(@namespace),
            ]));
        }
    }

    private void EnqueueReaction(Element element, Reaction reaction)
    {
        _reactions.GetOrCreateValue(element).Queue.Enqueue(reaction);
        if (_scopeDepth > 0)
        {
            (_queue ??= []).Add(element);
            return;
        }

        // No DOM operation is running: use the backup element queue, which a
        // microtask processes.
        if (_backupQueue is null)
        {
            _backupQueue = [];
            _realm.Microtasks.Enqueue(() =>
            {
                var backup = _backupQueue;
                _backupQueue = null;
                Invoke(backup);
            });
        }

        _backupQueue.Add(element);
    }

    // HTML §4.13.6 invoke custom element reactions.
    private void Invoke(List<Element> queue)
    {
        foreach (var element in queue)
        {
            if (!_reactions.TryGetValue(element, out var data))
            {
                continue;
            }

            while (data.Queue.TryDequeue(out var reaction))
            {
                try
                {
                    switch (reaction)
                    {
                        case Reaction.Upgrade upgrade:
                            RunUpgrade(element, upgrade.Definition);
                            break;
                        case Reaction.Callback callback:
                            AbstractOperations.Call(Vm, callback.Function,
                                JsValue.Object(DomWrappers.Wrap(_realm, element)), callback.Args);
                            break;
                    }
                }
                catch (JsThrow ex)
                {
                    Report(ex.Value);
                }
            }
        }
    }

    private void Report(JsValue error) =>
        EventTargetBinding.ReportException(_realm, error, "Uncaught (in custom element reaction)");

    private sealed class ElementReactions
    {
        public CustomElementDefinition? Definition { get; set; }

        public Queue<Reaction> Queue { get; } = new();
    }

    private abstract record Reaction
    {
        public sealed record Upgrade(CustomElementDefinition Definition) : Reaction;

        public sealed record Callback(JsValue Function, JsValue[] Args) : Reaction;
    }
}
