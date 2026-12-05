// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Bytecode;
using Starling.Js.Jit;

namespace Starling.Js.Runtime;

/// <summary>The baseline JIT's entry point (<see cref="OnLoopBackEdge"/>) and
/// the helpers compiled loop code calls. Helpers that can throw run after the
/// compiled code has stored the throwing instruction's resume offset in
/// <see cref="CallFrame.Ip"/>.</summary>
public sealed partial class JsVm
{
    [ThreadStatic] private static JsValue[]? t_jitScratch;

    /// <summary>Which tiers run hot loops in this VM.</summary>
    internal JitMode JitMode { get; set; } = JitTier.DefaultMode;

    /// <summary>Called by the dispatch loop after it takes a backward jump.
    /// <paramref name="ip"/> is the loop header and <paramref name="backEdgeEnd"/>
    /// the offset after the jump. Counts the back-edge, compiles the loop when it
    /// is hot, and runs compiled code from the header. On return the cached
    /// dispatch state names the instruction where the interpreter resumes.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void OnLoopBackEdge(CallFrame frame, int backEdgeEnd, ref int ip, ref int sp, ref int maxSp, ref JsValue[] stack)
    {
        var region = JitChunkState.For(frame.Chunk).GetOrAdd(ip);
        var tier = region.Tier;
        if (ReferenceEquals(tier, LoopTier.Disabled))
        {
            return;
        }

        var compiled = tier as CompiledLoop;
        if (compiled is null || backEdgeEnd > compiled.End)
        {
            if (JitMode != JitMode.Eager && ++region.BackEdges < JitTier.DefaultThreshold)
            {
                return;
            }

            compiled = CompileLoop(region, frame, ip, backEdgeEnd, sp, tier);
            if (compiled is null)
            {
                return;
            }
        }

        if (sp != compiled.EntrySp)
        {
            return;
        }

        frame.Ip = ip;
        frame.Sp = sp;
        frame.MaxSp = maxSp;
        var backEdges = 0;
        region.Entries++;
        int resume;
        try
        {
            resume = compiled.Body(this, frame, ref backEdges);
        }
        catch (InvalidProgramException)
        {
            // Raised by the JIT before the method's first instruction runs, so
            // the interpreter state is unchanged.
            region.Tier = LoopTier.Disabled;
            return;
        }
        catch (JsThrow)
        {
            // Values above the entry depth are dead: a handler resets sp to its
            // try's base, which lies at or below the entry depth.
            frame.Sp = compiled.EntrySp;
            ip = frame.Ip;
            sp = frame.Sp;
            maxSp = frame.MaxSp;
            stack = frame.Stack;
            throw;
        }

        if (resume < 0)
        {
            // Compile again for the values seen now, with wider representations.
            resume = ~resume;
            if (region.Typing > LocalTyping.Values)
            {
                region.Typing--;
            }

            region.Tier = LoopTier.Interpreted;
        }

        ip = resume;
        sp = frame.Sp;
        maxSp = frame.MaxSp;
        stack = frame.Stack;
        if (backEdges > 0)
        {
            region.EmptyEntries = 0;
        }
        else if (++region.EmptyEntries >= JitRegion.MaxEmptyEntries)
        {
            region.Tier = LoopTier.Disabled;
        }
    }

    private static CompiledLoop? CompileLoop(JitRegion region, CallFrame frame, int header, int backEdgeEnd, int entrySp, LoopTier previous)
    {
        var chunk = frame.Chunk;

        // Direct eval and a mapped arguments object read the frame's locals
        // while the loop runs; the compiled code guards LocalsEscaped again.
        var liveLocals = chunk.HasDirectEval || frame.LocalsEscaped ? null : frame.Locals;
        var end = previous is CompiledLoop old ? Math.Max(old.End, backEdgeEnd) : backEdgeEnd;
        CompiledLoopBody? body = null;
        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            if (RuntimeFeature.IsDynamicCodeCompiled && region.Compilations < JitRegion.MaxCompilations)
            {
                region.Compilations++;
                body = LoopCompiler.TryCompile(chunk, header, end, entrySp, MaxStack, liveLocals, region.Typing, out _);
            }
        }

        if (body is null)
        {
            region.Tier = LoopTier.Disabled;
            return null;
        }

        var compiled = new CompiledLoop(body, entrySp, end);
        region.Tier = compiled;
        return compiled;
    }

    // ----- Helpers called by compiled code -----

    /// <summary>Grows the frame's operand stack to hold <paramref name="sp"/>
    /// slots, sets <see cref="CallFrame.Sp"/> and returns the stack. The slots
    /// below the depth the region was entered with are already in place.</summary>
    internal static JsValue[] JitExitStack(CallFrame frame, int sp)
    {
        var stack = frame.Stack;
        while (sp > stack.Length)
        {
            GrowStack(frame, ref stack, frame.Sp, frame.MaxSp);
        }

        frame.Sp = sp;
        if (sp > frame.MaxSp)
        {
            frame.MaxSp = sp;
        }

        return stack;
    }

    internal void JitCheckAbort() => _runtime.AbortToken.ThrowIfCancellationRequested();

    internal JsObject JitTdzSentinel() => _runtime.Realm.TdzSentinel;

    internal JsThrow JitTdzError()
        => new(_runtime.Realm.NewReferenceError("Cannot access a lexical binding before initialization"));

    internal static JsValue JitReadUpvalue(IReadOnlyList<JsValue> upvalues, int index)
    {
        var upV = upvalues[index];
        return upV.IsObject && upV.AsObject is Cell c ? c.Value : upV;
    }

    internal static Cell JitUpvalueCell(IReadOnlyList<JsValue> upvalues, int index) => (Cell)upvalues[index].AsObject;

    internal static int JitToInt32(double d) => ToInt32(JsValue.Number(d));

    internal JsValue JitNewObject() => JsValue.Object(_runtime.Realm.NewOrdinaryObject());

    internal JsValue JitNewArray() => JsValue.Object(new JsArray(_runtime.Realm));

    internal JsValue JitAdd(JsValue a, JsValue b) => JsAdd(a, b);

    /// <summary>A numeric or bitwise operator through the interpreter's own
    /// implementation. The scratch stack never grows, and the operator pops
    /// its operands before it can re-enter script, so nested use is safe.</summary>
    internal JsValue JitArith(CallFrame frame, Opcode op, JsValue a, JsValue b)
    {
        var scratch = t_jitScratch ??= new JsValue[4];
        scratch[0] = a;
        scratch[1] = b;
        var sp = 2;
        var maxSp = 2;
        ExecArith(op, frame, ref scratch, ref sp, ref maxSp);
        return TakeScratchResult(scratch);
    }

    internal JsValue JitArith(CallFrame frame, Opcode op, JsValue v)
    {
        var scratch = t_jitScratch ??= new JsValue[4];
        scratch[0] = v;
        var sp = 1;
        var maxSp = 1;
        ExecArith(op, frame, ref scratch, ref sp, ref maxSp);
        return TakeScratchResult(scratch);
    }

    /// <summary>A comparison, <c>instanceof</c> or <c>in</c> through the
    /// interpreter's own implementation; see <see cref="JitArith(CallFrame, Opcode, JsValue, JsValue)"/>.</summary>
    internal JsValue JitCompare(CallFrame frame, Opcode op, JsValue a, JsValue b)
    {
        var scratch = t_jitScratch ??= new JsValue[4];
        scratch[0] = a;
        scratch[1] = b;
        var sp = 2;
        var maxSp = 2;
        ExecCompare(op, frame, ref scratch, ref sp, ref maxSp);
        return TakeScratchResult(scratch);
    }

    internal bool JitCompareBool(CallFrame frame, Opcode op, JsValue a, JsValue b)
        => JitCompare(frame, op, a, b).AsBool;

    internal JsValue JitTypeOf(CallFrame frame, JsValue v)
    {
        var scratch = t_jitScratch ??= new JsValue[4];
        scratch[0] = v;
        var sp = 1;
        var maxSp = 1;
        ExecCompare(Opcode.TypeOf, frame, ref scratch, ref sp, ref maxSp);
        return TakeScratchResult(scratch);
    }

    /// <summary>Runs a cold opcode through <see cref="DispatchCold"/> on the
    /// scratch stack holding its <paramref name="pops"/> operands, and returns
    /// the value it pushes (undefined when it pushes none). Only for opcodes
    /// that pop every operand before they can re-enter script.</summary>
    internal JsValue JitCold(CallFrame frame, Opcode op, int operandIp, int pops, JsValue a, JsValue b)
    {
        var scratch = t_jitScratch ??= new JsValue[4];
        scratch[0] = a;
        scratch[1] = b;
        var ip = operandIp;
        var sp = pops;
        var maxSp = pops;
        DispatchCold(op, frame, ref scratch, frame.Locals, ref ip, ref sp, ref maxSp);
        return sp > 0 ? TakeScratchResult(scratch) : default;
    }

    private static JsValue TakeScratchResult(JsValue[] scratch)
    {
        var result = scratch[0];
        scratch[0] = default;
        scratch[1] = default;
        return result;
    }

    internal JsValue JitToStringValue(JsValue v)
        => v.Kind == JsValueKind.String ? v : JsValue.String(AbstractOperations.ToStringJs(this, v));

    /// <summary>True when the interpreter would make this call without pushing
    /// a trampolined frame: a native, bound, Proxy or foreign-realm callable.
    /// Compiled code calls those itself and leaves the rest to the interpreter.</summary>
    internal bool JitCanCallDirect(JsValue callee) => IsCallableValue(callee) && !IsTrampolinable(callee, out _);

    internal static JsValue[] JitRentArgs(int count) => RentArgs(count);

    internal JsValue JitCallDirect(JsValue callee, JsValue receiver, JsValue[] args)
    {
        var result = AbstractOperations.Call(this, callee, receiver, args);
        ReturnArgs(args);
        return result;
    }

    // ----- Globals: one helper per opcode, each today's interpreter path -----

    internal JsValue JitLoadGlobal(CallFrame frame, int nameIdx)
    {
        var name = (string)frame.Constants[nameIdx]!;
        _lastLoadName = name;
        if (frame.FrameVarStore is not null && frame.FrameVarStore.TryGet(name, out var evCell))
        {
            return evCell.Value;
        }

        var realm = _runtime.Realm;
        if (realm.GlobalLexicals.Count != 0 && realm.GlobalLexicals.TryGetValue(name, out var lex))
        {
            if (!lex.Initialized)
            {
                throw new JsThrow(realm.NewReferenceError("Cannot access '" + name + "' before initialization"));
            }

            return lex.Value;
        }

        var globalObj = realm.GlobalObject;
        return AbstractOperations.Get(this, globalObj, name, JsValue.Object(globalObj));
    }

    internal JsValue JitLoadGlobalChecked(CallFrame frame, int nameIdx)
    {
        var name = (string)frame.Constants[nameIdx]!;
        _lastLoadName = name;
        if (frame.FrameVarStore is not null && frame.FrameVarStore.TryGet(name, out var evCell))
        {
            return evCell.Value;
        }

        var realm = _runtime.Realm;
        if (realm.GlobalLexicals.Count != 0 && realm.GlobalLexicals.TryGetValue(name, out var lex))
        {
            if (!lex.Initialized)
            {
                throw new JsThrow(realm.NewReferenceError("Cannot access '" + name + "' before initialization"));
            }

            return lex.Value;
        }

        var globalObj = realm.GlobalObject;
        if (!globalObj.Has(name))
        {
            if (realm.ThrowOnUnresolvedGlobalRead && !realm.LenientGlobalNames.Contains(name))
            {
                throw new JsThrow(realm.NewReferenceError(name + " is not defined"));
            }

            return JsValue.Undefined;
        }

        return AbstractOperations.Get(this, globalObj, name, JsValue.Object(globalObj));
    }

    internal void JitStoreGlobal(CallFrame frame, int nameIdx, JsValue value)
    {
        var name = (string)frame.Constants[nameIdx]!;
        if (frame.FrameVarStore is not null && frame.FrameVarStore.TryGet(name, out var evCell))
        {
            evCell.Value = value;
            return;
        }

        StoreGlobalEnvironment(frame, name, value);
    }

    // ----- Property access: the Dispatch arms' inline-cache paths -----
    // Keep these in step with the LoadProperty, StoreProperty, LoadComputed and
    // StoreComputed arms of Dispatch, which hold the same logic inline.

    internal JsValue JitLoadProperty(CallFrame frame, JsValue obj, int nameIdx, int cacheId)
    {
        var chunk = frame.Chunk;
        var name = (string)frame.Constants[nameIdx]!;
        _lastLoadName = name;
        if (obj.IsObject)
        {
            var o = obj.AsObject;
            var sh = o.Shape;
            if (cacheId == 0xFFFF)
            {
                return AbstractOperations.Get(this, o, name);
            }

            var ic = chunk.Caches[cacheId];
            if (sh is not null && ReferenceEquals(sh, ic.Shape) && o.SupportsInlineCache)
            {
                if (ic.Holder is null)
                {
                    return o.ReadSlot(ic.Slot);
                }

                if (ReferenceEquals(o.Prototype, ic.Holder) && ic.Epoch == JsObject.ProtoEpoch)
                {
                    return ic.Holder.ReadSlot(ic.Slot);
                }
            }

            var result = AbstractOperations.Get(this, o, name);
            if (sh is not null && o.SupportsInlineCache)
            {
                if (sh.TryGet(name, out var ownHit))
                {
                    chunk.Caches[cacheId] = new InlineCache { Shape = sh, Slot = ownHit.Slot };
                }
                else if (o.Prototype is { Shape: { } dsh } dp && dp.SupportsInlineCache
                    && dsh.TryGet(name, out var pp))
                {
                    chunk.Caches[cacheId] = new InlineCache
                    { Shape = sh, Slot = pp.Slot, Holder = dp, Epoch = JsObject.ProtoEpoch };
                }
            }

            return result;
        }

        if (obj.IsNullish)
        {
            throw new JsThrow(_runtime.Realm.NewTypeError(
                "Cannot read properties of " + NullishLabel(obj) + " (reading '" + name + "')"));
        }

        if (obj.IsString && name == "length")
        {
            return JsValue.Number(obj.StringLength);
        }

        if (obj.IsString && JsArray.IsArrayIndex(name, out _))
        {
            return AbstractOperations.Get(this, AbstractOperations.ToObject(_runtime.Realm, obj), name, obj);
        }

        var proto = PrimitivePrototype(obj);
        return proto is not null
            ? AbstractOperations.Get(this, proto, name, obj)
            : AbstractOperations.Get(this, AbstractOperations.ToObject(_runtime.Realm, obj), name, obj);
    }

    internal void JitStoreProperty(CallFrame frame, JsValue obj, JsValue value, int nameIdx, int cacheId)
    {
        var chunk = frame.Chunk;
        var name = (string)frame.Constants[nameIdx]!;
        if (obj.IsObject)
        {
            var o = obj.AsObject;
            var sh = o.Shape;
            if (cacheId != 0xFFFF && sh is not null && o.SupportsInlineCache)
            {
                var ic = chunk.Caches[cacheId];
                if (ReferenceEquals(sh, ic.Shape))
                {
                    if (ic.NextShape is null)
                    {
                        o.WriteSlot(ic.Slot, value);
                        return;
                    }

                    if (ReferenceEquals(o.Prototype, ic.Holder) && ic.Epoch == JsObject.ProtoEpoch)
                    {
                        o.FastAdd(ic.NextShape, ic.Slot, value);
                        return;
                    }
                }

                if (!AbstractOperations.Set(this, o, name, value))
                {
                    if (frame.FrameStrict)
                    {
                        throw new JsThrow(_runtime.Realm.NewTypeError(
                            "Cannot assign to read-only property '" + name + "'"));
                    }

                    return;
                }

                var after = o.Shape;
                if (after is not null && o.SupportsInlineCache
                    && after.TryGet(name, out var p) && p.Writable)
                {
                    if (ReferenceEquals(after, sh))
                    {
                        chunk.Caches[cacheId] = new InlineCache { Shape = sh, Slot = p.Slot };
                    }
                    else if (ChainSupportsInlineCache(o.Prototype))
                    {
                        chunk.Caches[cacheId] = new InlineCache { Shape = sh, Slot = p.Slot, NextShape = after, Holder = o.Prototype, Epoch = JsObject.ProtoEpoch };
                    }
                }

                return;
            }

            if (!AbstractOperations.Set(this, o, name, value) && frame.FrameStrict)
            {
                throw new JsThrow(_runtime.Realm.NewTypeError(
                    "Cannot assign to read-only property '" + name + "'"));
            }

            return;
        }

        if (obj.IsNullish)
        {
            throw new JsThrow(_runtime.Realm.NewTypeError(
                "Cannot set property '" + name + "' of " + NullishLabel(obj)));
        }

        StoreOnPrimitive(obj, JsPropertyKey.String(name), value, frame.FrameStrict);
    }

    internal JsValue JitLoadComputed(JsValue obj, JsValue key)
    {
        if (TryLoadIndexed(obj, key, out var indexed))
        {
            return indexed;
        }

        if (obj.IsNullish)
        {
            throw new JsThrow(_runtime.Realm.NewTypeError(
                "Cannot read properties of " + NullishLabel(obj) + " (reading computed key)"));
        }

        var propertyKey = AbstractOperations.ToPropertyKey(this, key);
        return obj.IsObject
            ? AbstractOperations.Get(this, obj.AsObject, propertyKey)
            : AbstractOperations.Get(this, AbstractOperations.ToObject(_runtime.Realm, obj), propertyKey, obj);
    }

    internal void JitStoreComputed(CallFrame frame, JsValue obj, JsValue key, JsValue value)
    {
        if (TryStoreIndexed(obj, key, value))
        {
            return;
        }

        var pk = AbstractOperations.ToPropertyKey(this, key);
        if (obj.IsNullish)
        {
            throw new JsThrow(_runtime.Realm.NewTypeError(
                "Cannot set property '" + pk + "' of " + NullishLabel(obj)));
        }

        if (obj.IsObject)
        {
            if (!AbstractOperations.Set(this, obj.AsObject, pk, value) && frame.FrameStrict)
            {
                throw new JsThrow(_runtime.Realm.NewTypeError(
                    "Cannot assign to read-only property '" + pk + "'"));
            }
        }
        else
        {
            StoreOnPrimitive(obj, pk, value, frame.FrameStrict);
        }
    }
}
