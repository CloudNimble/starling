// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

internal static partial class ReadableStreamOps
{
    /// <summary>ReadableStreamFromIterable.</summary>
    public static ReadableStream ReadableStreamFromIterable(JsRealm realm, JsValue asyncIterable)
    {
        var iteratorRecord = AsyncIteratorRecord.GetIterator(realm, asyncIterable);
        ReadableStream? stream = null;
        StartAlgorithm startAlgorithm = static () => JsValue.Undefined;
        JsPromise PullAlgorithm()
        {
            JsPromise nextPromise;
            try
            {
                nextPromise = StreamPromises.ResolvedWith(realm, iteratorRecord.Next());
            }
            catch (JsThrow ex)
            {
                return StreamPromises.RejectedWith(realm, ex.Value);
            }

            return StreamPromises.Transform(realm, nextPromise, iterResult =>
            {
                if (!iterResult.IsObject)
                {
                    throw StreamSupport.TypeError(realm, "The iterator's next() result is not an object.");
                }

                var vm = realm.ActiveVm;
                var controller = (ReadableStreamDefaultController)stream!.Controller;
                if (AbstractOperations.IteratorComplete(vm, iterResult))
                {
                    ReadableStreamDefaultControllerClose(controller);
                }
                else
                {
                    ReadableStreamDefaultControllerEnqueue(controller, AbstractOperations.IteratorValue(vm, iterResult));
                }

                return JsValue.Undefined;
            });
        }

        JsPromise CancelAlgorithm(JsValue reason)
        {
            JsValue returnResult;
            try
            {
                if (!iteratorRecord.TryReturn(reason, out returnResult))
                {
                    return StreamPromises.ResolvedWithUndefined(realm);
                }
            }
            catch (JsThrow ex)
            {
                return StreamPromises.RejectedWith(realm, ex.Value);
            }

            return StreamPromises.Transform(realm, StreamPromises.ResolvedWith(realm, returnResult), iterResult =>
                iterResult.IsObject
                    ? JsValue.Undefined
                    : throw StreamSupport.TypeError(realm, "The iterator's return() result is not an object."));
        }

        stream = CreateReadableStream(realm, startAlgorithm, PullAlgorithm, CancelAlgorithm, 0);
        return stream;
    }

    /// <summary>The result of GetIterator(obj, async). A sync iterator is read
    /// through the steps of CreateAsyncFromSyncIterator.</summary>
    private sealed class AsyncIteratorRecord
    {
        private readonly JsRealm _realm;
        private readonly JsValue _iterator;
        private readonly JsValue _nextMethod;
        private readonly bool _fromSync;

        private AsyncIteratorRecord(JsRealm realm, JsValue iterator, JsValue nextMethod, bool fromSync)
        {
            _realm = realm;
            _iterator = iterator;
            _nextMethod = nextMethod;
            _fromSync = fromSync;
        }

        /// <summary>GetIterator(obj, async).</summary>
        public static AsyncIteratorRecord GetIterator(JsRealm realm, JsValue value)
        {
            var vm = realm.ActiveVm;
            if (value.IsNullish)
            {
                throw StreamSupport.TypeError(realm, "The value is not async iterable.");
            }

            var method = AbstractOperations.GetMethod(vm, value, SymbolCtor.AsyncIterator);
            if (method.IsNullish)
            {
                var syncRecord = AbstractOperations.GetIterator(realm, vm, value);
                return new AsyncIteratorRecord(realm, syncRecord.Iterator, syncRecord.NextMethod, fromSync: true);
            }

            var iterator = AbstractOperations.Call(vm, method, value, []);
            if (!iterator.IsObject)
            {
                throw StreamSupport.TypeError(realm, "The async iterator method did not return an object.");
            }

            return new AsyncIteratorRecord(realm, iterator, AbstractOperations.Get(vm, iterator.AsObject, "next"), fromSync: false);
        }

        /// <summary>IteratorNext. Returns the result object, or for a sync
        /// iterator a promise for a result whose value is awaited.</summary>
        public JsValue Next()
        {
            var result = AbstractOperations.Call(_realm.ActiveVm, _nextMethod, _iterator, []);
            if (!_fromSync)
            {
                return result;
            }

            if (!result.IsObject)
            {
                throw StreamSupport.TypeError(_realm, "The iterator's next() result is not an object.");
            }

            return JsValue.Object(AsyncFromSyncIteratorContinuation(result, closeOnRejection: true));
        }

        /// <summary>Calls the iterator's <c>return</c> method. Returns false when
        /// there is none.</summary>
        public bool TryReturn(JsValue reason, out JsValue result)
        {
            var vm = _realm.ActiveVm;
            var returnMethod = AbstractOperations.GetMethod(vm, _iterator, "return");
            if (returnMethod.IsNullish)
            {
                result = JsValue.Undefined;
                return false;
            }

            result = AbstractOperations.Call(vm, returnMethod, _iterator, [reason]);
            if (_fromSync)
            {
                if (!result.IsObject)
                {
                    throw StreamSupport.TypeError(_realm, "The iterator's return() result is not an object.");
                }

                result = JsValue.Object(AsyncFromSyncIteratorContinuation(result, closeOnRejection: false));
            }

            return true;
        }

        /// <summary>AsyncFromSyncIteratorContinuation: a promise for
        /// <c>{ value: await result.value, done }</c>.</summary>
        private JsPromise AsyncFromSyncIteratorContinuation(JsValue result, bool closeOnRejection)
        {
            var realm = _realm;
            var vm = realm.ActiveVm;
            bool done = AbstractOperations.IteratorComplete(vm, result);
            var value = AbstractOperations.IteratorValue(vm, result);
            var valueWrapper = StreamPromises.ResolvedWith(realm, value);
            return StreamPromises.Transform(realm, valueWrapper, v => StreamSupport.ReadResult(realm, v, done),
                done || !closeOnRejection
                    ? null
                    : reason =>
                    {
                        AbstractOperations.IteratorClose(realm.ActiveVm, new IteratorRecord(_iterator, _nextMethod, Done: false), isThrowing: true);
                        throw new JsThrow(reason);
                    });
        }
    }
}
