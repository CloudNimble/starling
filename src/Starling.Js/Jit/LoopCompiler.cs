// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using Starling.Js.Bytecode;

namespace Starling.Js.Jit;

/// <summary>
/// Compiles one loop region of a chunk to a <see cref="DynamicMethod"/> that
/// the interpreter enters at the loop header (on-stack replacement at the
/// back-edge).
/// </summary>
/// <remarks>
/// <para>The region is every instruction reachable from the header within
/// [header, end) through supported opcodes. An unsupported opcode, a pop below
/// the entry depth, and a jump that leaves the region become exits: the code
/// writes the live operand stack to the frame and returns the offset where the
/// interpreter resumes.</para>
/// <para>Operand-stack values live in IL locals, one set per stack depth.
/// Within a basic block a value may stay an unboxed double, a bool, or a
/// compile-time constant; at a block boundary every slot becomes a
/// <see cref="Runtime.JsValue"/> in its depth's value local, so all branches
/// into a block agree on where values are.</para>
/// <para>Number operands take inline paths. Anything else calls the
/// interpreter's own implementation of the opcode through a
/// <c>JsVm.Jit*</c> helper, after storing the instruction's resume offset in
/// <see cref="Runtime.CallFrame.Ip"/> so a throw reports and unwinds from the
/// right place. A numeric operator whose slow path yields a BigInt exits after
/// the instruction, so its result can stay a double.</para>
/// </remarks>
[RequiresDynamicCode("Emits IL for JS loops; callers check RuntimeFeature.IsDynamicCodeSupported.")]
internal sealed partial class LoopCompiler
{
    private readonly Chunk _chunk;
    private readonly byte[] _code;
    private readonly int _header;
    private readonly int _end;
    private readonly int _entrySp;
    private readonly int _maxStack;
    private readonly Dictionary<int, Insn> _insns = [];

    private LoopCompiler(Chunk chunk, int header, int end, int entrySp, int maxStack)
    {
        _chunk = chunk;
        _code = chunk.Code;
        _header = header;
        _end = end;
        _entrySp = entrySp;
        _maxStack = maxStack;
    }

    /// <summary>Compiles the loop whose header is <paramref name="header"/> and
    /// whose furthest back-edge ends at <paramref name="end"/>, entered with the
    /// operand stack at <paramref name="entrySp"/>. Returns null, with the
    /// reason in <paramref name="failure"/>, when the region cannot compile.</summary>
    public static CompiledLoopBody? TryCompile(Chunk chunk, int header, int end, int entrySp, int maxStack, out string? failure)
    {
        try
        {
            var compiler = new LoopCompiler(chunk, header, end, entrySp, maxStack);
            failure = compiler.Analyze();
            return failure is null ? compiler.Emit() : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            failure = ex.Message;
            return null;
        }
    }

    // ----- Analysis -----

    /// <summary>One bytecode instruction of the region.</summary>
    private sealed class Insn(Opcode op, int ip)
    {
        public Opcode Op { get; } = op;

        public int Ip { get; } = ip;

        /// <summary>Offset of the following instruction. Unset for an exit.</summary>
        public int Next { get; set; }

        /// <summary>First operand: constant, slot, upvalue or name index, or argc.</summary>
        public int A { get; set; }

        /// <summary>Second operand: the inline-cache id of a named property access.</summary>
        public int B { get; set; }

        /// <summary>Jump target, or -1.</summary>
        public int Target { get; set; } = -1;

        /// <summary>Operand-stack depth before the instruction, relative to the entry depth.</summary>
        public int DepthIn { get; set; }

        /// <summary>Compiled as a return to the interpreter at <see cref="Ip"/>.</summary>
        public bool IsExit { get; set; }

        public bool IsLabel { get; set; }

        public Label Label { get; set; }
    }

    private bool InRegion(int ip) => ip >= _header && ip < _end;

    /// <summary>Finds the region's instructions and their stack depths.
    /// Returns null on success, else why the region cannot compile.</summary>
    private string? Analyze()
    {
        var work = new Stack<Insn>();
        if (!Enqueue(work, _header, 0))
        {
            return "inconsistent stack depth";
        }

        while (work.TryPop(out var insn))
        {
            if (insn.IsExit)
            {
                continue;
            }

            var (pops, pushes) = StackEffect(insn);
            if (insn.DepthIn < pops)
            {
                insn.IsExit = true;
                continue;
            }

            var depthOut = insn.DepthIn - pops + pushes;
            if (_entrySp + depthOut > _maxStack)
            {
                return "operand stack too deep";
            }

            if (insn.Op != Opcode.Jump && !Enqueue(work, insn.Next, depthOut))
            {
                return "inconsistent stack depth";
            }

            if (insn.Target >= 0 && !Enqueue(work, insn.Target, depthOut))
            {
                return "inconsistent stack depth";
            }
        }

        if (!_insns.TryGetValue(_end - 5, out var backEdge) || backEdge.IsExit || backEdge.Target != _header)
        {
            return "every path from the header exits before the back-edge";
        }

        _insns[_header].IsLabel = true;
        foreach (var insn in _insns.Values)
        {
            if (!insn.IsExit && insn.Target >= 0 && _insns.TryGetValue(insn.Target, out var target))
            {
                target.IsLabel = true;
            }
        }

        return null;
    }

    /// <summary>Queues the instruction at <paramref name="ip"/> with the given
    /// entry depth. False when it was already reached with another depth.</summary>
    private bool Enqueue(Stack<Insn> work, int ip, int depth)
    {
        if (!InRegion(ip))
        {
            return true;
        }

        if (_insns.TryGetValue(ip, out var seen))
        {
            return seen.DepthIn == depth;
        }

        var insn = Decode(ip);
        insn.DepthIn = depth;
        _insns.Add(ip, insn);
        work.Push(insn);
        return true;
    }

    private int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_code.AsSpan(at, 2));

    private int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(_code.AsSpan(at, 4));

    /// <summary>Decodes a supported instruction. Any other opcode becomes an exit.</summary>
    private Insn Decode(int ip)
    {
        var op = (Opcode)_code[ip];
        var insn = new Insn(op, ip);
        switch (op)
        {
            case Opcode.Nop:
            case Opcode.LoadTrue:
            case Opcode.LoadFalse:
            case Opcode.LoadNull:
            case Opcode.LoadUndefined:
            case Opcode.LoadZero:
            case Opcode.LoadThis:
            case Opcode.NewObject:
            case Opcode.NewArray:
            case Opcode.Pop:
            case Opcode.Dup:
            case Opcode.Dup2:
            case Opcode.Swap:
            case Opcode.Add:
            case Opcode.Sub:
            case Opcode.Mul:
            case Opcode.Div:
            case Opcode.Mod:
            case Opcode.Pow:
            case Opcode.Neg:
            case Opcode.UnaryPlus:
            case Opcode.ToNumeric:
            case Opcode.ToStringValue:
            case Opcode.Inc:
            case Opcode.Dec:
            case Opcode.BitOr:
            case Opcode.BitAnd:
            case Opcode.BitXor:
            case Opcode.BitNot:
            case Opcode.Shl:
            case Opcode.Shr:
            case Opcode.Ushr:
            case Opcode.Not:
            case Opcode.Eq:
            case Opcode.NEq:
            case Opcode.StrictEq:
            case Opcode.StrictNEq:
            case Opcode.Lt:
            case Opcode.LtEq:
            case Opcode.Gt:
            case Opcode.GtEq:
            case Opcode.TypeOf:
            case Opcode.Instanceof:
            case Opcode.In:
            case Opcode.LoadComputed:
            case Opcode.StoreComputed:
            case Opcode.ForInKeyExists:
            case Opcode.DeleteProperty:
                insn.Next = ip + 1;
                break;

            case Opcode.LoadConst:
                insn.A = U16(ip + 1);
                insn.Next = ip + 3;
                insn.IsExit = _chunk.Constants[insn.A] is JsBigIntPlaceholder;
                break;

            case Opcode.LoadLocal:
            case Opcode.StoreLocal:
            case Opcode.DeclareLocal:
            case Opcode.DeclareLocalTdz:
            case Opcode.LoadLocalChecked:
            case Opcode.InitCellLocal:
            case Opcode.InitCellLocalTdz:
            case Opcode.LoadCellLocal:
            case Opcode.LoadCellLocalChecked:
            case Opcode.StoreCellLocal:
            case Opcode.StoreCellLocalChecked:
            case Opcode.RefreshLetBinding:
            case Opcode.LoadUpvalue:
            case Opcode.LoadUpvalueChecked:
            case Opcode.LoadUpvalueCell:
            case Opcode.StoreUpvalue:
            case Opcode.StoreUpvalueChecked:
            case Opcode.LoadGlobal:
            case Opcode.LoadGlobalChecked:
            case Opcode.StoreGlobal:
            case Opcode.DeclareGlobalVar:
                insn.A = U16(ip + 1);
                insn.Next = ip + 3;
                break;

            case Opcode.LoadProperty:
            case Opcode.StoreProperty:
                insn.A = U16(ip + 1);
                insn.B = U16(ip + 3);
                insn.Next = ip + 5;
                break;

            case Opcode.Jump:
            case Opcode.JumpIfTrue:
            case Opcode.JumpIfFalse:
            case Opcode.JumpIfNotNullish:
                insn.Next = ip + 5;
                insn.Target = insn.Next + I32(ip + 1);
                break;

            case Opcode.Call:
            case Opcode.CallMethod:
                insn.A = _code[ip + 1];
                insn.Next = ip + 2;
                break;

            default:
                insn.IsExit = true;
                break;
        }

        return insn;
    }

    /// <summary>Values an instruction pops and then pushes.</summary>
    private static (int Pops, int Pushes) StackEffect(Insn insn) => insn.Op switch
    {
        Opcode.Nop or Opcode.Jump or Opcode.DeclareLocal or Opcode.DeclareLocalTdz
            or Opcode.InitCellLocal or Opcode.InitCellLocalTdz or Opcode.RefreshLetBinding
            or Opcode.DeclareGlobalVar => (0, 0),
        Opcode.LoadConst or Opcode.LoadTrue or Opcode.LoadFalse or Opcode.LoadNull or Opcode.LoadUndefined
            or Opcode.LoadZero or Opcode.LoadThis or Opcode.NewObject or Opcode.NewArray
            or Opcode.LoadLocal or Opcode.LoadLocalChecked or Opcode.LoadCellLocal or Opcode.LoadCellLocalChecked
            or Opcode.LoadUpvalue or Opcode.LoadUpvalueChecked or Opcode.LoadUpvalueCell
            or Opcode.LoadGlobal or Opcode.LoadGlobalChecked => (0, 1),
        Opcode.StoreLocal or Opcode.StoreCellLocal or Opcode.StoreCellLocalChecked or Opcode.StoreUpvalue
            or Opcode.StoreUpvalueChecked or Opcode.StoreGlobal or Opcode.Pop
            or Opcode.JumpIfTrue or Opcode.JumpIfFalse or Opcode.JumpIfNotNullish => (1, 0),
        Opcode.Dup => (1, 2),
        Opcode.Dup2 => (2, 4),
        Opcode.Swap => (2, 2),
        Opcode.Neg or Opcode.UnaryPlus or Opcode.ToNumeric or Opcode.ToStringValue or Opcode.Inc or Opcode.Dec
            or Opcode.BitNot or Opcode.Not or Opcode.TypeOf or Opcode.LoadProperty => (1, 1),
        Opcode.Add or Opcode.Sub or Opcode.Mul or Opcode.Div or Opcode.Mod or Opcode.Pow
            or Opcode.BitOr or Opcode.BitAnd or Opcode.BitXor or Opcode.Shl or Opcode.Shr or Opcode.Ushr
            or Opcode.Eq or Opcode.NEq or Opcode.StrictEq or Opcode.StrictNEq
            or Opcode.Lt or Opcode.LtEq or Opcode.Gt or Opcode.GtEq
            or Opcode.Instanceof or Opcode.In or Opcode.LoadComputed or Opcode.StoreProperty
            or Opcode.ForInKeyExists or Opcode.DeleteProperty => (2, 1),
        Opcode.StoreComputed => (3, 1),
        Opcode.Call => (insn.A + 1, 1),
        Opcode.CallMethod => (insn.A + 2, 1),
        _ => throw new InvalidOperationException($"no stack effect for {insn.Op}"),
    };
}
