// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class MutationObservationBindings
{
    private static partial Func<MutationObserver> ConstructMutationObserver(JsRealm realm, MutationCallbackAdapter callback) => () =>
    {
        bool queued = false;
        return new MutationObserver(observer =>
        {
            if (queued)
            {
                return;
            }
            queued = true;
            realm.Microtasks.Enqueue(() =>
            {
                queued = false;
                var records = observer.TakeRecords();
                if (records.Count != 0)
                {
                    callback.InvokeAndReport(IdlInterfaces.Wrap(realm, observer), WrapRecords(realm, records), observer);
                }
            });
        });
    };

    private static partial JsValue MutationObserverObserve(JsRealm realm, MutationObserver self, JsValue[] args)
    {
        var target = IdlMarshal.ToInterface<Node>(realm, IdlMarshal.Argument(args, 0), "Node");
        self.Observe(target, ParseOptions(realm, IdlMarshal.Argument(args, 1)));
        return JsValue.Undefined;
    }

    private static partial JsValue MutationObserverTakeRecords(JsRealm realm, MutationObserver self, JsObject wrapper) =>
        JsValue.Object(new JsArray(realm, WrapRecords(realm, self.TakeRecords())));

    private static JsValue[] WrapRecords(JsRealm realm, IReadOnlyList<MutationRecord> records)
    {
        JsValue WrapNode(Node? n) => n is null ? JsValue.Null : JsValue.Object(DomWrappers.Wrap(realm, n));
        var batch = new JsValue[records.Count];
        for (int i = 0; i < records.Count; i++)
        {
            var record = records[i];
            var children = record as MutationRecord.Children;
            var attribute = record as MutationRecord.Attribute;
            var r = new JsObject(realm.MutationRecordPrototype);
            void Set(string name, JsValue value) => r.DefineOwnProperty(name, PropertyDescriptor.Data(value, writable: false, enumerable: true, configurable: true));
            Set("type", JsValue.String(record switch
            {
                MutationRecord.Children => "childList",
                MutationRecord.Attribute => "attributes",
                MutationRecord.Data => "characterData",
                _ => throw new InvalidOperationException()
            }));
            Set("target", WrapNode(record.Target));
            Set("addedNodes", IdlMarshal.WrapNodeArray(realm, children?.Added ?? []));
            Set("removedNodes", IdlMarshal.WrapNodeArray(realm, children?.Removed ?? []));
            Set("previousSibling", WrapNode(children?.Previous));
            Set("nextSibling", WrapNode(children?.Next));
            Set("attributeName", IdlMarshal.WrapString(attribute?.Name));
            Set("attributeNamespace", JsValue.Null);
            Set("oldValue", IdlMarshal.WrapString(attribute?.OldValue ?? (record as MutationRecord.Data)?.OldValue));
            batch[i] = JsValue.Object(r);
        }
        return batch;
    }
    private static MutationObserverInit ParseOptions(JsRealm realm, JsValue raw)
    {
        if (!raw.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("MutationObserver.observe: options must be an object"));
        }

        // Web IDL: a dictionary member exists unless its value is undefined. Returns null when it does not exist.
        static bool? Member(JsObject options, string name)
        {
            var value = options.Get(name);
            return value.IsUndefined ? null : JsValue.ToBoolean(value);
        }

        var o = raw.AsObject;
        var childList = JsValue.ToBoolean(o.Get("childList"));
        var attributes = Member(o, "attributes");
        var characterData = Member(o, "characterData");
        var subtree = JsValue.ToBoolean(o.Get("subtree"));
        var attributeOldValue = Member(o, "attributeOldValue");
        var characterDataOldValue = Member(o, "characterDataOldValue");

        List<string>? attributeFilter = null;
        var afRaw = o.Get("attributeFilter");
        if (!afRaw.IsUndefined)
        {
            if (!afRaw.IsObject || afRaw.AsObject is not JsArray arr)
            {
                throw new JsThrow(realm.NewTypeError("MutationObserver.observe: attributeFilter must be a sequence of strings"));
            }

            attributeFilter = new List<string>(arr.Length);
            for (var i = 0; i < arr.Length; i++)
            {
                attributeFilter.Add(JsValue.ToStringValue(arr[i]));
            }
        }

        // DOM §4.3.1 observe() steps 1 to 6.
        if ((attributeOldValue is not null || attributeFilter is not null) && attributes is null)
        {
            attributes = true;
        }

        if (characterDataOldValue is not null && characterData is null)
        {
            characterData = true;
        }

        static ObservedValue Select(bool? enabled, bool? oldValue) => enabled != true ? ObservedValue.Ignore : oldValue == true ? ObservedValue.ChangesWithOldValue : ObservedValue.Changes;
        var init = MutationObserverInit.Create(childList, Select(attributes, attributeOldValue), Select(characterData, characterDataOldValue), subtree, attributeFilter)
            ?? throw new JsThrow(realm.NewTypeError("MutationObserver.observe: options must include at least one of childList, attributes, or characterData"));

        if (attributeOldValue == true && attributes == false)
        {
            throw new JsThrow(realm.NewTypeError("MutationObserver.observe: attributeOldValue is true but attributes is false"));
        }

        if (attributeFilter is not null && attributes == false)
        {
            throw new JsThrow(realm.NewTypeError("MutationObserver.observe: attributeFilter is present but attributes is false"));
        }

        if (characterDataOldValue == true && characterData == false)
        {
            throw new JsThrow(realm.NewTypeError("MutationObserver.observe: characterDataOldValue is true but characterData is false"));
        }

        return init;
    }
}
