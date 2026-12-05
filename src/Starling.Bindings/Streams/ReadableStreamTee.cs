// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Runtime;

namespace Starling.Bindings.Streams;

internal static partial class ReadableStreamOps
{
    /// <summary>ReadableStreamTee. Chunks are not cloned for the second branch
    /// of a default stream, as for the <c>tee()</c> method.</summary>
    public static (ReadableStream Branch1, ReadableStream Branch2) ReadableStreamTee(ReadableStream stream) =>
        stream.Controller is ReadableByteStreamController
            ? new ReadableByteStreamTeeState(stream).Start()
            : new ReadableStreamDefaultTeeState(stream).Start();

    /// <summary>The shared state of ReadableStreamDefaultTee.</summary>
    private sealed class ReadableStreamDefaultTeeState(ReadableStream stream)
    {
        private readonly JsRealm _realm = stream.Realm;
        private readonly ReadableStreamDefaultReader _reader = AcquireReadableStreamDefaultReader(stream);
        private readonly JsPromise _cancelPromise = StreamPromises.New(stream.Realm);
        private bool _cancelResolved;
        private bool _reading;
        private bool _readAgain;
        private bool _canceled1;
        private bool _canceled2;
        private JsValue _reason1;
        private JsValue _reason2;
        private ReadableStream? _branch1;
        private ReadableStream? _branch2;

        private ReadableStreamDefaultController Controller1 => (ReadableStreamDefaultController)_branch1!.Controller;

        private ReadableStreamDefaultController Controller2 => (ReadableStreamDefaultController)_branch2!.Controller;

        public (ReadableStream, ReadableStream) Start()
        {
            StartAlgorithm startAlgorithm = static () => JsValue.Undefined;
            _branch1 = CreateReadableStream(_realm, startAlgorithm, PullAlgorithm, Cancel1Algorithm);
            _branch2 = CreateReadableStream(_realm, startAlgorithm, PullAlgorithm, Cancel2Algorithm);
            StreamPromises.UponRejection(_realm, _reader.ClosedPromise, r =>
            {
                ReadableStreamDefaultControllerError(Controller1, r);
                ReadableStreamDefaultControllerError(Controller2, r);
                if (!_canceled1 || !_canceled2)
                {
                    ResolveCancelPromise(JsValue.Undefined);
                }
            });
            return (_branch1, _branch2);
        }

        private JsPromise PullAlgorithm()
        {
            if (_reading)
            {
                _readAgain = true;
                return StreamPromises.ResolvedWithUndefined(_realm);
            }

            _reading = true;
            ReadableStreamDefaultReaderRead(_reader, new ReadRequest(
                chunk => _realm.Microtasks.Enqueue(() =>
                {
                    // A microtask gives a stream error the chance to reach both
                    // branches before a chunk that was already available.
                    _readAgain = false;
                    if (!_canceled1)
                    {
                        ReadableStreamDefaultControllerEnqueue(Controller1, chunk);
                    }

                    if (!_canceled2)
                    {
                        ReadableStreamDefaultControllerEnqueue(Controller2, chunk);
                    }

                    _reading = false;
                    if (_readAgain)
                    {
                        PullAlgorithm();
                    }
                }),
                () =>
                {
                    _reading = false;
                    StreamNesting.Run(_realm, () =>
                    {
                        if (!_canceled1)
                        {
                            ReadableStreamDefaultControllerClose(Controller1);
                        }

                        if (!_canceled2)
                        {
                            ReadableStreamDefaultControllerClose(Controller2);
                        }

                        if (!_canceled1 || !_canceled2)
                        {
                            ResolveCancelPromise(JsValue.Undefined);
                        }
                    });
                },
                _ => _reading = false));
            return StreamPromises.ResolvedWithUndefined(_realm);
        }

        private JsPromise Cancel1Algorithm(JsValue reason)
        {
            _canceled1 = true;
            _reason1 = reason;
            if (_canceled2)
            {
                CancelSource();
            }

            return _cancelPromise;
        }

        private JsPromise Cancel2Algorithm(JsValue reason)
        {
            _canceled2 = true;
            _reason2 = reason;
            if (_canceled1)
            {
                CancelSource();
            }

            return _cancelPromise;
        }

        private void CancelSource()
        {
            var compositeReason = JsValue.Object(new JsArray(_realm, [_reason1, _reason2]));
            StreamNesting.Run(_realm, () =>
            {
                var cancelResult = ReadableStreamCancel(stream, compositeReason);
                ResolveCancelPromise(JsValue.Object(cancelResult));
            });
        }

        private void ResolveCancelPromise(JsValue value)
        {
            if (!_cancelResolved)
            {
                _cancelResolved = true;
                StreamPromises.Resolve(_realm, _cancelPromise, value);
            }
        }
    }

    /// <summary>The shared state of ReadableByteStreamTee.</summary>
    private sealed class ReadableByteStreamTeeState(ReadableStream stream)
    {
        private readonly JsRealm _realm = stream.Realm;
        private readonly JsPromise _cancelPromise = StreamPromises.New(stream.Realm);
        private ReadableStreamGenericReader _reader = AcquireReadableStreamDefaultReader(stream);
        private bool _cancelResolved;
        private bool _reading;
        private bool _readAgainForBranch1;
        private bool _readAgainForBranch2;
        private bool _canceled1;
        private bool _canceled2;
        private JsValue _reason1;
        private JsValue _reason2;
        private ReadableStream? _branch1;
        private ReadableStream? _branch2;

        private ReadableByteStreamController Controller1 => (ReadableByteStreamController)_branch1!.Controller;

        private ReadableByteStreamController Controller2 => (ReadableByteStreamController)_branch2!.Controller;

        public (ReadableStream, ReadableStream) Start()
        {
            StartAlgorithm startAlgorithm = static () => JsValue.Undefined;
            _branch1 = CreateReadableByteStream(_realm, startAlgorithm, Pull1Algorithm, Cancel1Algorithm);
            _branch2 = CreateReadableByteStream(_realm, startAlgorithm, Pull2Algorithm, Cancel2Algorithm);
            ForwardReaderError(_reader);
            return (_branch1, _branch2);
        }

        private void ForwardReaderError(ReadableStreamGenericReader thisReader) =>
            StreamPromises.UponRejection(_realm, thisReader.ClosedPromise, r =>
            {
                if (!ReferenceEquals(thisReader, _reader))
                {
                    return;
                }

                ReadableByteStreamControllerError(Controller1, r);
                ReadableByteStreamControllerError(Controller2, r);
                if (!_canceled1 || !_canceled2)
                {
                    ResolveCancelPromise(JsValue.Undefined);
                }
            });

        private void PullWithDefaultReader()
        {
            if (_reader is ReadableStreamBYOBReader byobReader)
            {
                ReadableStreamBYOBReaderRelease(byobReader);
                _reader = AcquireReadableStreamDefaultReader(stream);
                ForwardReaderError(_reader);
            }

            ReadableStreamDefaultReaderRead((ReadableStreamDefaultReader)_reader, new ReadRequest(
                chunk => _realm.Microtasks.Enqueue(() =>
                {
                    _readAgainForBranch1 = false;
                    _readAgainForBranch2 = false;
                    var chunk1 = chunk.AsObject;
                    var chunk2 = chunk.AsObject;
                    if (!_canceled1 && !_canceled2)
                    {
                        try
                        {
                            chunk2 = ByteStreamSupport.CloneAsUint8Array(_realm, chunk.AsObject);
                        }
                        catch (JsThrow ex)
                        {
                            ReadableByteStreamControllerError(Controller1, ex.Value);
                            ReadableByteStreamControllerError(Controller2, ex.Value);
                            ResolveCancelPromise(JsValue.Object(ReadableStreamCancel(stream, ex.Value)));
                            return;
                        }
                    }

                    if (!_canceled1)
                    {
                        ReadableByteStreamControllerEnqueue(Controller1, chunk1);
                    }

                    if (!_canceled2)
                    {
                        ReadableByteStreamControllerEnqueue(Controller2, chunk2);
                    }

                    _reading = false;
                    PullAgainIfRequested();
                }),
                () =>
                {
                    _reading = false;
                    StreamNesting.Run(_realm, () =>
                    {
                        if (!_canceled1)
                        {
                            ReadableByteStreamControllerClose(Controller1);
                        }

                        if (!_canceled2)
                        {
                            ReadableByteStreamControllerClose(Controller2);
                        }

                        if (Controller1.PendingPullIntos.Count > 0)
                        {
                            ReadableByteStreamControllerRespond(Controller1, 0);
                        }

                        if (Controller2.PendingPullIntos.Count > 0)
                        {
                            ReadableByteStreamControllerRespond(Controller2, 0);
                        }

                        if (!_canceled1 || !_canceled2)
                        {
                            ResolveCancelPromise(JsValue.Undefined);
                        }
                    });
                },
                _ => _reading = false));
        }

        private void PullWithBYOBReader(JsObject view, bool forBranch2)
        {
            if (_reader is ReadableStreamDefaultReader defaultReader)
            {
                ReadableStreamDefaultReaderRelease(defaultReader);
                _reader = AcquireReadableStreamBYOBReader(stream);
                ForwardReaderError(_reader);
            }

            var byobBranch = forBranch2 ? _branch2! : _branch1!;
            var otherBranch = forBranch2 ? _branch1! : _branch2!;
            var byobController = (ReadableByteStreamController)byobBranch.Controller;
            var otherController = (ReadableByteStreamController)otherBranch.Controller;
            ReadableStreamBYOBReaderRead((ReadableStreamBYOBReader)_reader, view, 1, new ReadIntoRequest(
                chunk => _realm.Microtasks.Enqueue(() =>
                {
                    _readAgainForBranch1 = false;
                    _readAgainForBranch2 = false;
                    bool byobCanceled = forBranch2 ? _canceled2 : _canceled1;
                    bool otherCanceled = forBranch2 ? _canceled1 : _canceled2;
                    if (!otherCanceled)
                    {
                        JsObject clonedChunk;
                        try
                        {
                            clonedChunk = ByteStreamSupport.CloneAsUint8Array(_realm, chunk.AsObject);
                        }
                        catch (JsThrow ex)
                        {
                            ReadableByteStreamControllerError(byobController, ex.Value);
                            ReadableByteStreamControllerError(otherController, ex.Value);
                            ResolveCancelPromise(JsValue.Object(ReadableStreamCancel(stream, ex.Value)));
                            return;
                        }

                        if (!byobCanceled)
                        {
                            ReadableByteStreamControllerRespondWithNewView(byobController, chunk.AsObject);
                        }

                        ReadableByteStreamControllerEnqueue(otherController, clonedChunk);
                    }
                    else if (!byobCanceled)
                    {
                        ReadableByteStreamControllerRespondWithNewView(byobController, chunk.AsObject);
                    }

                    _reading = false;
                    PullAgainIfRequested();
                }),
                chunk => StreamNesting.Run(_realm, () =>
                {
                    _reading = false;
                    bool byobCanceled = forBranch2 ? _canceled2 : _canceled1;
                    bool otherCanceled = forBranch2 ? _canceled1 : _canceled2;
                    if (!byobCanceled)
                    {
                        ReadableByteStreamControllerClose(byobController);
                    }

                    if (!otherCanceled)
                    {
                        ReadableByteStreamControllerClose(otherController);
                    }

                    if (!chunk.IsUndefined)
                    {
                        if (!byobCanceled)
                        {
                            ReadableByteStreamControllerRespondWithNewView(byobController, chunk.AsObject);
                        }

                        if (!otherCanceled && otherController.PendingPullIntos.Count > 0)
                        {
                            ReadableByteStreamControllerRespond(otherController, 0);
                        }
                    }

                    if (!byobCanceled || !otherCanceled)
                    {
                        ResolveCancelPromise(JsValue.Undefined);
                    }
                }),
                _ => _reading = false));
        }

        private void PullAgainIfRequested()
        {
            if (_readAgainForBranch1)
            {
                Pull1Algorithm();
            }
            else if (_readAgainForBranch2)
            {
                Pull2Algorithm();
            }
        }

        private JsPromise Pull1Algorithm() => PullBranch(forBranch2: false);

        private JsPromise Pull2Algorithm() => PullBranch(forBranch2: true);

        private JsPromise PullBranch(bool forBranch2)
        {
            if (_reading)
            {
                if (forBranch2)
                {
                    _readAgainForBranch2 = true;
                }
                else
                {
                    _readAgainForBranch1 = true;
                }

                return StreamPromises.ResolvedWithUndefined(_realm);
            }

            _reading = true;
            var byobRequest = ReadableByteStreamControllerGetBYOBRequest(forBranch2 ? Controller2 : Controller1);
            if (byobRequest is null)
            {
                PullWithDefaultReader();
            }
            else
            {
                PullWithBYOBReader(byobRequest.View!, forBranch2);
            }

            return StreamPromises.ResolvedWithUndefined(_realm);
        }

        private JsPromise Cancel1Algorithm(JsValue reason)
        {
            _canceled1 = true;
            _reason1 = reason;
            if (_canceled2)
            {
                CancelSource();
            }

            return _cancelPromise;
        }

        private JsPromise Cancel2Algorithm(JsValue reason)
        {
            _canceled2 = true;
            _reason2 = reason;
            if (_canceled1)
            {
                CancelSource();
            }

            return _cancelPromise;
        }

        private void CancelSource()
        {
            var compositeReason = JsValue.Object(new JsArray(_realm, [_reason1, _reason2]));
            StreamNesting.Run(_realm, () =>
            {
                var cancelResult = ReadableStreamCancel(stream, compositeReason);
                ResolveCancelPromise(JsValue.Object(cancelResult));
            });
        }

        private void ResolveCancelPromise(JsValue value)
        {
            if (!_cancelResolved)
            {
                _cancelResolved = true;
                StreamPromises.Resolve(_realm, _cancelPromise, value);
            }
        }
    }
}
