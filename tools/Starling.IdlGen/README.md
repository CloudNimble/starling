# Web IDL binding generator

Generates Starling DOM bindings from the pinned Web Interface Definition
Language (Web IDL) files in `testdata/webref/idl/`.

Run from the repo root:

```bash
dotnet run --project tools/Starling.IdlGen -- parse
dotnet run --project tools/Starling.IdlGen -- model
dotnet run --project tools/Starling.IdlGen -- emit
```

- `parse` checks each input file and prints a summary. It takes an optional
  directory, such as a webref checkout.
- `model` merges partial interfaces and mixins, then lists unresolved includes.
- `emit` writes to `src/Starling.Bindings/Generated/`: the declarative members
  to `DeclarativeMembers.g.cs` and one `{Name}Bindings.g.cs` file for each group
  of interface bindings. It also writes the surface manifest to
  `testdata/webref/core-dom-surface.json`.
- `manifest` writes only the surface manifest. It records member names,
  argument counts, nullability, and property descriptors for binding tests.

The core DOM manifest derives descriptors from the merged IDL for eleven
interfaces. The runtime harness checks the shape of the constants, the
`DomTree` extension members and the hand-written members in
`Data/core-dom-required.json`. The [whole-surface baseline](#whole-surface-baseline)
checks coverage independently of which installer supplies a member.

```bash
dotnet build src/Starling.Bindings/Starling.Bindings.csproj
dotnet test tests/Starling.IdlGen.Tests
dotnet test tests/Starling.Bindings.Tests
dotnet test tests/Starling.BindingSurface.Tests
```

## Declarative members

`Emit/DeclarativeMembersEmitter.cs` emits declarative members for every
interface that the input exposes on `Window`:

- constants,
- event handler attributes,
- attributes that reflect a content attribute (`[Reflect]` and its variants),
- enumerated attributes listed in `Data/html-enumerated.json`,
- the HTML element interfaces, with their parents and their tag names.

These members need no code of their own. Do not write one by hand. `emit` prints
how many members of the surface are in each group.

- The tag names come from `testdata/webref/elements/html.json`. The tags that
  the HTML Standard lists as obsolete are not in that file. Their rows are in
  `Data/html-obsolete-elements.json`, from "Requirements for implementations"
  in the Obsolete features section of the standard.
- `src/Starling.Bindings/DeclarativeMembers.cs` defines the members at run time.
  It skips an interface that Starling does not expose, and it does not replace
  a member that a hand-written installer defined.
- The value rules of reflected attributes are in
  `src/Starling.Dom/ReflectedAttributes.cs`.
- Each enumerated row names one IDL attribute, its content attribute, its
  canonical keywords, and its missing and invalid defaults. `empty` names a
  canonical keyword when the empty string is an alias. A null missing default
  identifies a nullable attribute; the generator checks it against the IDL.
  Rows come from the pinned WPT `html/dom` reflection tables. The HTML Standard
  supplies the [form methods](https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#attr-fs-method)
  and [link destinations](https://html.spec.whatwg.org/multipage/semantics.html#attr-link-as).
  Starling chooses `metadata` for both implementation-defined `preload` defaults.
- A `WindowEventHandlers` accessor on `body` or `frameset` uses the active
  document's Window. The [six Window-reflecting handlers](https://html.spec.whatwg.org/multipage/webappapis.html#window-reflecting-body-element-event-handler-set)
  on `HTMLElement.prototype` use the same rule for those two receivers only.
- `HTMLElement.hidden` and `tabIndex` have their own runtime calls. `hidden`
  has a union type and the Hidden Until Found state. The `tabIndex` default
  depends on the element.
- `OwnCall` in the emitter gives other members a runtime call of their own,
  where the IDL does not describe the value rules or marks them only with
  `[ReflectSetter]`:
  - the URL members of `a` and `area` (`HyperlinkElementUtils`, and `href`
    with its stringifier),
  - `nonce`, which uses an internal slot,
  - `form.action`, `formAction` and `base.href`, which fall back to the
    document's URL,
  - the `meter` values, `option.label` and `option.value`, and `autocomplete`
    on input, select and textarea,
  - `width` and `height` of `img`, `input` and `canvas`, `input.size` and
    `iframe.srcdoc`,
  - the legacy colors of `Document`, which reflect the body element.
- An enumerated data row may name a `[ReflectSetter]` attribute, such as
  `button.type`. The row's keyword table then gives the getter.
- `[LegacyNullToEmptyString]` string attributes write the empty string for null.
- Not generated: other attributes with `[ReflectSetter]`, enumerated attributes
  without data rows, and the four
  legacy touch handlers, which a user agent without touch input does not expose.

## Interface bindings

`Emit/InterfaceBindingsEmitter.cs` emits the complete binding of each interface
in a group: the interface object, the prototype chain, and each member on the
object that Web IDL names. Use this path to bind a new interface or to replace
a hand-written installer.

A group is one file in `Data/interface-bindings/`, such as `range.json`. For
the group named `Range`, `emit` writes the class `RangeBindings` to
`Generated/RangeBindings.g.cs`. A hand-written installer calls
`RangeBindings.Install(realm)`. Put interfaces in one group when one installer
call can define them together. A member of one group can take or return an
interface of another group. The installer of that other group must run first
when the interface is a parent.

For a member, the generated code converts the receiver and the arguments, then
calls the C# member with the Pascal-case name on the implementation type. For
example, `Range.setStart(node, offset)` calls `DomRange.SetStart(Node, int)`.
The C# compiler checks that call. A missing member or a wrong type fails the
build of `Starling.Bindings`.

Put the behavior of a member in the engine module that owns it:

- as a member of the implementation type, or
- as a C# `extension` member in a module that the type cannot reference. For
  example, `Range.createContextualFragment` needs the HTML parser, so it is an
  extension on `DomRange` in `Starling.Html`.

New and migrated API behavior belongs outside `Starling.Bindings`. That module
keeps generated code, the runtime (`IdlInterfaces.cs` and `IdlMarshal.cs`) and
explicit JavaScript bridges. Native installers remain for members not yet
converted to generated contracts.

`emit` gives each member one of three kinds and prints the counts:

| Kind | Meaning | Configuration |
| --- | --- | --- |
| `Typed` | The generated code calls the C# member | None |
| `EscapeHatch` | A hand-written `partial` method handles a member that needs the realm, wrapper or script values | `escapeHatches` |
| `NotImplemented` | This group does not generate the member | `notImplemented` |

`emit` fails when it has no conversion for a member that neither list names,
and when a list names a member that does not exist.

Most omitted members are absent. An existing installer can supply one, such as
XHR's `onreadystatechange` data property. Use the runtime surface check, not
the omission count, to measure missing APIs.

Operation escape hatches receive converted arguments when every argument type
has a generator conversion. The generator checks the receiver and required
argument count first. Otherwise, the escape hatch receives `JsValue[]` and owns
argument conversion. Constructor escape hatches also receive `JsValue[]`.

The other keys of a group:

- `interfaces`: each generated interface and its implementation type. A
  subclass of an implementation type gets the prototype of its nearest bound
  base type. A parent
  in the same group comes before its children. `parent` can preserve an existing
  chain when an intermediate interface is absent. `allowMissingParent` permits
  an external parent to be absent during standalone installation; it preserves
  the existing `Object.prototype` fallback rather than installing another global.
- `extensions`: attributes and operations that the generator adds to an interface that a
  hand-written installer defines. `Window` has no implementation type, so its
  operations are escape hatches. `target` preserves an existing placement on a
  broader prototype without changing the IDL member used for conversion.
- `instanceMembers`: selected own members installed on an existing object,
  bound to its captured implementation. This preserves existing borrowed-call
  behavior without introducing globals or prototypes. `getterOnly` preserves
  existing read-only exposure of selected attributes.
- `namespaces`: imports for this group, in addition to the shared imports.
- `callbacks`: callback types this group converts at its Web IDL boundary.
  The generator reads the arguments, operation name and result type from IDL.
  An observer adapter requires a callable and reports thrown exceptions. Its
  caller supplies the callback receiver and wraps each record. The adapter
  creates the record array in the callback's realm. `NodeFilter` accepts a
  callable or an object. It looks up `acceptNode` on each invocation, converts
  the result to `unsigned short`, and propagates exceptions to traversal.
  These groups do not implement callbacks with optional or variadic arguments,
  promise results, or multiple callback-interface operations.
  Callable filters use their function realm for result conversion. Ordinary
  filter objects use the binding realm because the VM does not store their
  allocation realm.
- `implementedAs`: an optional map from `Interface.member` to a single C#
  identifier. For example, `Node.insertBefore` calls `Node.PreInsert`, which
  checks hierarchy constraints before inserting the node. An entry cannot
  contain a C# expression.
- `associatedDocumentConstructors`: interfaces whose constructor gets the
  associated `Document` of the global object as its first argument.

`Data/interface-bindings.json` holds what every group shares:

- `eventTargets`: interfaces that a hand-written installer defines, with their
  implementation types. A generated member can take or return them.
- `externalInterfaces`: other hand-written interfaces with known implementation
  types, such as existing event wrappers. They can supply receivers, arguments
  and external parent prototypes.
- `namespaces`: the namespaces of the implementation types and of their
  extension members.

`Headers` and `URLSearchParams` use one constructor escape hatch each to
read the initializer's iterator or record properties. Their other members are
typed. A string-pair iterable binds the implementation's `Entries` property.
The iterator and `forEach` observe changes between steps. `HttpHeaders` keeps
raw wire fields separate and supplies a sorted, combined view for script.
`UrlSearchParams` updates its associated `URL` without replacing the wrapper.
Only sessions with fetch installed expose `Headers`.

`Storage` binds all six members directly to `StorageArea` in
`Starling.Js.Hosting`. Its generated named-property contract uses the shared
legacy-object runtime and the generated prototype. The generated installer
registers the wrapper before its implementation is first wrapped.

`History` binds `length` and `scrollRestoration` directly to `SessionHistory`.
The host contract uses the `ScrollRestoration` enum (`Auto` or `Manual`). Replace
the former `ManualScrollRestoration` boolean with `SessionHistory.ScrollRestoration`.
Its six other members use escape hatches for structured cloning, per-wrapper
state identity and `popstate` delivery. Their argument checks and conversions
are generated. A borrowed getter or traversal method uses the receiver's realm
for state objects and events. Neither migration changes host ownership or the
[storage and navigation limits](../../docs/page-session.md#ownership-and-failures).

`IdleDeadline` binds to the loop's `IdleDeadline` in `Starling.Common`. The two
Window operations are escape hatches that reach the session's `WebEventLoop`,
so only a script session exposes them, like `requestAnimationFrame`.
`navigator.webdriver` is hand-written because the pinned IDL has no WebDriver
fragment.

Both interfaces expose non-constructible interface objects and IDL prototype
members. Calls with invalid receivers or missing required arguments throw
`TypeError`. `pushState` and `replaceState` convert the required `unused` string
argument before cloning, even though the host does not use it.

The generator converts these types: `boolean`, `unsigned short`,
`unsigned long`, `long` (as an argument), `short` (as a result), `DOMString`,
an interface with an implementation type, and dictionaries with required members
or boolean members that default to false. Writable attributes use the IDL conversion for setters.
The DOM tree group also uses nullable strings, live `HTMLCollection` results,
node and string arrays, and variadic `(Node or DOMString)` arguments. Selector
operations call extension members in `Starling.Css.Selectors`. The element's
`attributes` and `classList` getters cache script wrappers. Its `setAttribute`
escape hatch notifies the realm after writing a `src` attribute.

It also converts `ByteString` and `USVString` arguments, nullable `USVString`
arguments, nullable results of these types, and sequences of these strings as
results. `any` arguments pass through as `JsValue` for script bridges.
Enumeration attributes map to a C# enum with Pascal-case value names. The
generator rejects values that cannot map to identifiers. Enumeration setters
ignore unknown strings, as Web IDL requires.

Named getter, setter and deleter operations generate prototype methods. The
`exotics` list also generates indexed and named property contracts for `NodeList`,
`HTMLCollection`, `DOMTokenList`, `NamedNodeMap`, `CSSStyleDeclaration` and
`Storage`. Each entry names its implementation and, for named properties, the
member supplying supported names. An indexed getter with a non-nullable result
supports the indices below `length`. `namedGetter` selects a distinct
exact-name lookup when the prototype method folds case. The generator reads getter, setter and deleter signatures
and `[LegacyUnenumerableNamedProperties]` from IDL. The shared runtime handles
property descriptors, key order, prototype shadowing and writes. This contract
does not cover indexed setters, anonymous special operations, globals, derived
exotic interfaces or `[LegacyOverrideBuiltIns]`. General writes with a distinct
receiver and assignments to shadowed Storage names remain unsupported.

A generated interface with an indexed property getter and no iterable
declaration gets `%Array.prototype.values%` as its `Symbol.iterator`, as Web IDL
requires. `NamedNodeMap` and `CSSStyleDeclaration` are the ones today. `DOMTokenList` has an iterable
declaration, so its escape hatch defines the iterator.

A read-only attribute with `[Replaceable]` gets the setter that Web IDL defines:
assignment gives the receiver an own data property of that name. A page can then
declare its own global `origin` or `scrollX`. Escape-hatch attributes do not get it.

Static operations require explicit escape hatches. A static operation uses the key
`Interface.static.member`; an instance member uses `Interface.member`.
Overloads register one operation with the minimum required argument count.
The FormData overload shape selects a string or interface by brand with two
arguments. Three or more arguments select the longer signature. Other overload
sets still require an escape hatch.

Constructor preparation converts arguments and returns a `Func<T>` factory.
The runtime reads `new.target.prototype` after conversion and before it calls
the factory. An escape constructor must leave API validation and initialization
in the factory. A `BufferSource` input retains its view until that call.
Calls without `new` fail before conversion. A non-object prototype falls back
to the interface prototype installed in `new.target`'s function realm, without
reading a replaced global constructor.

Hand-written constructors do not use the preparation contract. They call
`IdlInterfaces.RequireNew` and `IdlInterfaces.NewTargetPrototype`, which apply
the same `new` check and prototype rule. Their cross-realm fallback reads the
interface object from the global of `new.target`'s function realm.

Buffered `[NewObject] Promise<T>` methods return a typed fulfillment value.
The runtime creates an intrinsic promise and rejects receiver, conversion and
implementation errors. Fetch JSON readers retain a realm hook for `%JSON.parse%`.
The codec bindings accept fixed-length shared and non-shared buffer sources,
including views. They obtain the byte range after argument conversion, and
reject resizable buffers. Count dictionaries write their numeric properties
in IDL order.

Writable escape attributes supply `GetInterfaceMember` and `SetInterfaceMember`
hooks. Non-string-pair iterables require an explicit installer escape. Typed
variadic `DOMString` operations receive a `string[]` after all conversions
finish. Restricted `double` rejects non-finite input; `unrestricted double`
accepts it. Optional strings and `any` arguments preserve their IDL defaults.

Static attributes, anonymous special operations, general dictionary conversion
and general overload resolution remain unsupported. Native JS data-property
shapes and values that the generator cannot convert remain explicit bridges.

## Migrated behavior and remaining bridges

Generated contracts cover selected members in all eight migration areas.
This is not a complete conversion of every installer or web API.

| Area | Behavior owner | Hand-written bridge responsibilities |
| --- | --- | --- |
| Storage and History | `Starling.Js.Hosting` | Structured cloning, realm-local state and events |
| DOM and HTML | `Starling.Dom`, `Starling.Html`, `Starling.Css`, `Starling.Js.Hosting` | Cross-realm errors, wrapper identity, layout hosts, overloaded arguments and JS result shapes |
| Events, traversal and collections | `Starling.Dom` | Event callbacks, filter identity, init dictionaries and iteration |
| URL, binary/form data and encoding | `Starling.Url`, `Starling.Net`, `Starling.Common` | Constructor inputs, FormData entry results and iteration, and `Blob.slice` index conversion |
| Fetch and XHR | `Starling.Net` | JS body inputs, JSON parsing, asynchronous network requests, abort signals and event delivery |
| Observers | `Starling.Dom`, `Starling.Js.Hosting` | Microtask scheduling and record marshalling |
| CSS, fonts and animations | `Starling.Css`, `Starling.Js.Hosting` | Promises, keyframe inputs, host notifications, dynamic properties and JS lists |
| Window and host services | `Starling.Js.Hosting`, `Starling.Html`, `Starling.Net` | Realm creation, script evaluation, callback dispatch and native data-property shapes |

Generated receiver checks, argument conversion and function lengths follow
the pinned IDL where supported. Existing own-property placements and captured
receivers use `instanceMembers`. This can correct invalid-call behavior without
adding a web API implementation. Legacy stubs and missing features remain:
for example, ResizeObserver does not deliver records, Fetch bodies are buffered,
and cross-document history traversal is still host-limited.

## Whole-surface baseline

`Surface/WindowSurface.cs` lists every interface, namespace and member that the
input files expose on `Window`. `tests/Starling.BindingSurface.Tests` asks a
script session which of them exist and compares the answer with
`testdata/webref/window-surface-baseline.txt`. The check is presence only.

The test fails when a member is lost or added. After an intended change, write
the baseline again and commit it:

```bash
STARLING_UPDATE_SURFACE=1 dotnet test tests/Starling.BindingSurface.Tests
```

See the [snapshot notes](../../testdata/webref/README.md) to refresh the inputs.
