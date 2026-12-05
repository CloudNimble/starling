using System.Runtime.CompilerServices;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// Installs the JS-visible <c>DOMException</c> (DOM §4.4) — the error type DOM
/// methods throw and that <c>assert_throws_dom</c> checks. An instance carries
/// own <c>name</c>/<c>message</c>; the prototype computes the legacy <c>code</c>
/// from the name and exposes the legacy numeric constants (also on the
/// constructor). Exposed as a global and on the window.
/// </summary>
public static class DomExceptionBinding
{
    // DOM §4.4 "Error names" → legacy code. Names not listed have code 0.
    private static readonly (string Name, int Code)[] NameCodes =
    {
        ("IndexSizeError", 1), ("HierarchyRequestError", 3), ("WrongDocumentError", 4),
        ("InvalidCharacterError", 5), ("NoModificationAllowedError", 7), ("NotFoundError", 8),
        ("NotSupportedError", 9), ("InUseAttributeError", 10), ("InvalidStateError", 11),
        ("SyntaxError", 12), ("InvalidModificationError", 13), ("NamespaceError", 14),
        ("InvalidAccessError", 15), ("SecurityError", 18), ("NetworkError", 19),
        ("AbortError", 20), ("URLMismatchError", 21), ("QuotaExceededError", 22),
        ("TimeoutError", 23), ("InvalidNodeTypeError", 24), ("DataCloneError", 25),
    };

    // Legacy code constants (incl. ones with no modern name) — on ctor + prototype.
    private static readonly (string Const, int Val)[] Constants =
    {
        ("INDEX_SIZE_ERR", 1), ("DOMSTRING_SIZE_ERR", 2), ("HIERARCHY_REQUEST_ERR", 3),
        ("WRONG_DOCUMENT_ERR", 4), ("INVALID_CHARACTER_ERR", 5), ("NO_DATA_ALLOWED_ERR", 6),
        ("NO_MODIFICATION_ALLOWED_ERR", 7), ("NOT_FOUND_ERR", 8), ("NOT_SUPPORTED_ERR", 9),
        ("INUSE_ATTRIBUTE_ERR", 10), ("INVALID_STATE_ERR", 11), ("SYNTAX_ERR", 12),
        ("INVALID_MODIFICATION_ERR", 13), ("NAMESPACE_ERR", 14), ("INVALID_ACCESS_ERR", 15),
        ("VALIDATION_ERR", 16), ("TYPE_MISMATCH_ERR", 17), ("SECURITY_ERR", 18),
        ("NETWORK_ERR", 19), ("ABORT_ERR", 20), ("URL_MISMATCH_ERR", 21),
        ("QUOTA_EXCEEDED_ERR", 22), ("TIMEOUT_ERR", 23), ("INVALID_NODE_TYPE_ERR", 24),
        ("DATA_CLONE_ERR", 25),
    };

    public static void Install(JsRealm realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        if (realm.DomExceptionPrototype is not null)
        {
            return; // idempotent
        }

        var proto = new JsObject(realm.ObjectPrototype);
        realm.DomExceptionPrototype = proto;

        realm.NativeExceptionTranslator ??= static (r, ex) => ex switch
        {
            Starling.Dom.DomException dx => Make(r, dx.Name, dx.Message),
            Starling.Dom.DomRangeException rx => Make(r, rx.DomName, rx.Message),
            _ => (JsValue?)null,
        };

        EventTargetBinding.DefineAccessor(realm, proto, "code", (thisV, _) =>
        {
            var n = thisV.IsObject ? thisV.AsObject.Get("name") : JsValue.Undefined;
            var name = n.IsString ? n.AsString : "";
            foreach (var (cn, code) in NameCodes)
            {
                if (cn == name)
                {
                    return JsValue.Number(code);
                }
            }

            return JsValue.Number(0);
        });
        EventTargetBinding.DefineMethod(realm, proto, "toString", (thisV, _) =>
        {
            if (!thisV.IsObject)
            {
                return JsValue.String("Error");
            }

            var name = thisV.AsObject.Get("name");
            var msg = thisV.AsObject.Get("message");
            var ns = name.IsString ? name.AsString : "Error";
            var ms = msg.IsString ? msg.AsString : "";
            return JsValue.String(ms.Length > 0 ? ns + ": " + ms : ns);
        }, length: 0);
        foreach (var (c, v) in Constants)
        {
            proto.DefineOwnProperty(c, PropertyDescriptor.Data(JsValue.Number(v), writable: false, enumerable: true, configurable: false));
        }

        var ctor = new JsNativeFunction(realm, "DOMException", 0, (newTarget, args) =>
        {
            IdlInterfaces.RequireNew(realm, newTarget, "DOMException");
            var message = args.Length > 0 && !args[0].IsUndefined ? IdlMarshal.ToDomString(realm, args[0]) : "";
            var name = args.Length > 1 && !args[1].IsUndefined ? IdlMarshal.ToDomString(realm, args[1]) : "Error";
            var instance = MakeInstance(realm, name, message);
            instance.SetPrototypeOf(IdlInterfaces.NewTargetPrototype(realm, newTarget, "DOMException", proto));
            return JsValue.Object(instance);
        }, isConstructor: true);
        ctor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(proto), writable: false, enumerable: false, configurable: false));
        proto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        foreach (var (c, v) in Constants)
        {
            ctor.DefineOwnProperty(c, PropertyDescriptor.Data(JsValue.Number(v), writable: false, enumerable: true, configurable: false));
        }

        realm.GlobalObject.DefineOwnProperty("DOMException",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        InstallQuotaExceededError(realm, ctor, proto);
    }

    private static readonly ConditionalWeakTable<JsRealm, JsObject> QuotaPrototypes = new();

    /// <summary>A <c>QuotaExceededError</c> instance (Web IDL §2.8.3). Null
    /// means the quota or request is unknown.</summary>
    private sealed class QuotaExceededErrorObject(JsObject prototype, double? quota, double? requested) : JsObject(prototype)
    {
        public double? Quota { get; } = quota;
        public double? Requested { get; } = requested;
    }

    // Web IDL §2.8.3: the DOMException-derived interface. Its instances carry
    // own name and message like every DOMException here, so the generated
    // wrapper path does not fit.
    private static void InstallQuotaExceededError(JsRealm realm, JsObject domException, JsObject domExceptionPrototype)
    {
        const string Name = "QuotaExceededError";
        var proto = new JsObject(domExceptionPrototype);
        QuotaPrototypes.AddOrUpdate(realm, proto);
        var ctor = new JsNativeFunction(realm, Name, 0, (newTarget, args) =>
        {
            IdlInterfaces.RequireNew(realm, newTarget, Name);
            var message = args.Length > 0 && !args[0].IsUndefined ? IdlMarshal.ToDomString(realm, args[0]) : "";
            var options = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 1), "QuotaExceededErrorOptions");
            var quota = OptionalSize(realm, IdlMarshal.DictionaryMember(realm, options, "quota"), "quota");
            var requested = OptionalSize(realm, IdlMarshal.DictionaryMember(realm, options, "requested"), "requested");
            if (quota is { } q && requested is { } r && r < q)
            {
                throw new JsThrow(realm.NewRangeError("QuotaExceededError: requested must not be less than quota."));
            }

            var instance = new QuotaExceededErrorObject(IdlInterfaces.NewTargetPrototype(realm, newTarget, Name, proto), quota, requested);
            instance.DefineOwnProperty("name", PropertyDescriptor.Data(JsValue.String(Name), writable: true, enumerable: false, configurable: true));
            instance.DefineOwnProperty("message", PropertyDescriptor.Data(JsValue.String(message), writable: true, enumerable: false, configurable: true));
            return JsValue.Object(instance);
        }, isConstructor: true);
        ctor.SetPrototypeOf(domException);
        ctor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(proto), writable: false, enumerable: false, configurable: false));
        proto.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
        proto.DefineOwnProperty(SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String(Name), writable: false, enumerable: false, configurable: true));
        IdlInterfaces.Getter(realm, proto, "quota", thisValue => Nullable(Receiver(thisValue, "quota").Quota));
        IdlInterfaces.Getter(realm, proto, "requested", thisValue => Nullable(Receiver(thisValue, "requested").Requested));
        realm.GlobalObject.DefineOwnProperty(Name,
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));

        QuotaExceededErrorObject Receiver(JsValue thisValue, string member) =>
            thisValue.IsObject && thisValue.AsObject is QuotaExceededErrorObject error
                ? error
                : throw new JsThrow(realm.NewTypeError($"QuotaExceededError.{member}: illegal invocation."));

        static JsValue Nullable(double? value) => value is { } number ? JsValue.Number(number) : JsValue.Null;
    }

    private static double? OptionalSize(JsRealm realm, JsValue value, string member)
    {
        if (value.IsUndefined)
        {
            return null;
        }

        var number = IdlMarshal.ToDouble(realm, value);
        return number >= 0 ? number : throw new JsThrow(realm.NewRangeError($"QuotaExceededError: {member} must not be negative."));
    }

    private static JsObject MakeInstance(JsRealm realm, string name, string message) =>
        Describe(new JsObject(realm.DomExceptionPrototype!), name, message);

    // Web IDL §2.8.3: the platform throws QuotaExceededError as the derived
    // interface, with quota and requested unknown when the thrower does not say.
    private static JsObject MakeThrown(JsRealm realm, string name, string message) =>
        name == "QuotaExceededError" && QuotaPrototypes.TryGetValue(realm, out var quotaPrototype)
            ? Describe(new QuotaExceededErrorObject(quotaPrototype, null, null), name, message)
            : MakeInstance(realm, name, message);

    private static JsObject Describe(JsObject o, string name, string message)
    {
        o.DefineOwnProperty("name", PropertyDescriptor.Data(JsValue.String(name), writable: true, enumerable: false, configurable: true));
        o.DefineOwnProperty("message", PropertyDescriptor.Data(JsValue.String(message), writable: true, enumerable: false, configurable: true));
        return o;
    }

    /// <summary>Build a <see cref="JsThrow"/> carrying a DOMException with the
    /// given DOM error name (§4.4) — for bindings to throw.</summary>
    public static JsThrow Throw(JsRealm realm, string name, string message = "")
        => new(JsValue.Object(MakeThrown(realm, name, message)));

    /// <summary>Build a real DOMException value (not thrown) with the given DOM
    /// error name, so its <c>constructor</c> is the realm's DOMException — for
    /// bindings that need a DOMException as a value (e.g. AbortSignal.reason).</summary>
    public static JsValue Make(JsRealm realm, string name, string message = "")
        => JsValue.Object(MakeThrown(realm, name, message));
}
