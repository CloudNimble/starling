// SPDX-License-Identifier: Apache-2.0
using System.Reflection;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Js.Jit;

/// <summary>Fields, methods and constructors that compiled loop code uses.
/// <see cref="JsValue"/>'s payload fields are private; the dynamic methods
/// skip visibility checks to read them.</summary>
internal static class JitMembers
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    public static readonly FieldInfo ValueKind = Required(typeof(JsValue).GetField(nameof(JsValue.Kind), Instance));
    public static readonly FieldInfo ValueNumber = Required(typeof(JsValue).GetField("_num", Instance));
    public static readonly FieldInfo ValueRef = Required(typeof(JsValue).GetField("_ref", Instance));
    public static readonly FieldInfo Undefined = Required(typeof(JsValue).GetField(nameof(JsValue.Undefined), Static));
    public static readonly FieldInfo Null = Required(typeof(JsValue).GetField(nameof(JsValue.Null), Static));
    public static readonly FieldInfo True = Required(typeof(JsValue).GetField(nameof(JsValue.True), Static));
    public static readonly FieldInfo False = Required(typeof(JsValue).GetField(nameof(JsValue.False), Static));
    public static readonly MethodInfo NumberValue = Required(typeof(JsValue).GetMethod(nameof(JsValue.Number), Static, [typeof(double)]));
    public static readonly MethodInfo BooleanValue = Required(typeof(JsValue).GetMethod(nameof(JsValue.Boolean), Static, [typeof(bool)]));
    public static readonly MethodInfo ObjectValue = Required(typeof(JsValue).GetMethod(nameof(JsValue.Object), Static, [typeof(JsObject)]));
    public static readonly MethodInfo ToBoolean = Required(typeof(JsValue).GetMethod(nameof(JsValue.ToBoolean), Static, [typeof(JsValue)]));
    public static readonly MethodInfo StrictEquals = Required(typeof(JsValue).GetMethod(nameof(JsValue.StrictEquals), Static, [typeof(JsValue), typeof(JsValue)]));

    public static readonly FieldInfo FrameLocals = Required(typeof(CallFrame).GetField(nameof(CallFrame.Locals), Instance));
    public static readonly FieldInfo FrameUpvalues = Required(typeof(CallFrame).GetField(nameof(CallFrame.Upvalues), Instance));
    public static readonly FieldInfo FrameLocalsEscaped = Required(typeof(CallFrame).GetField(nameof(CallFrame.LocalsEscaped), Instance));
    public static readonly FieldInfo FrameIp = Required(typeof(CallFrame).GetField(nameof(CallFrame.Ip), Instance));
    public static readonly FieldInfo FrameThis = Required(typeof(CallFrame).GetField(nameof(CallFrame.ThisV), Instance));

    public static readonly FieldInfo CellValue = Required(typeof(Cell).GetField(nameof(Cell.Value), Instance));
    public static readonly ConstructorInfo NewCell = Required(typeof(Cell).GetConstructor([typeof(JsValue)]));
    public static readonly MethodInfo UpvalueAt = Required(typeof(IReadOnlyList<JsValue>).GetMethod("get_Item", Instance, [typeof(int)]));

    public static readonly MethodInfo ToInt32 = Required(typeof(JitOps).GetMethod(nameof(JitOps.ToInt32), Static, [typeof(double)]));
    public static readonly MethodInfo Mod = Required(typeof(JitOps).GetMethod(nameof(JitOps.Mod), Static, [typeof(double), typeof(double)]));
    public static readonly MethodInfo ModByPositiveInt = Required(typeof(JitOps).GetMethod(nameof(JitOps.ModByPositiveInt), Static, [typeof(double), typeof(int)]));
    public static readonly MethodInfo Truncate = Required(typeof(JitOps).GetMethod(nameof(JitOps.Truncate), Static, [typeof(double)]));
    public static readonly MethodInfo IsExactInt32 = Required(typeof(JitOps).GetMethod(nameof(JitOps.IsExactInt32), Static, [typeof(double), typeof(int)]));
    public static readonly MethodInfo KeepInFrame = Required(typeof(JitOps).GetMethod(nameof(JitOps.KeepInFrame), Static, [typeof(JsValue[]).MakeByRefType(), typeof(JsVm).MakeByRefType(), typeof(CallFrame).MakeByRefType()]));
    public static readonly MethodInfo Truthy = Required(typeof(JitOps).GetMethod(nameof(JitOps.Truthy), Static, [typeof(double)]));
    public static readonly MethodInfo Pow = Required(typeof(MathObj).GetMethod(nameof(MathObj.Pow), Static, [typeof(double), typeof(double)]));

    public static readonly MethodInfo ExitStack = VmMethod(nameof(JsVm.JitExitStack), typeof(CallFrame), typeof(int));
    public static readonly MethodInfo CheckAbort = VmMethod(nameof(JsVm.JitCheckAbort));
    public static readonly MethodInfo AbortRequested = VmMethod(nameof(JsVm.JitAbortRequested));
    public static readonly MethodInfo ReadGlobalBinding = VmMethod(nameof(JsVm.JitReadGlobalBinding), typeof(CallFrame), typeof(int), typeof(JsValue).MakeByRefType());
    public static readonly MethodInfo NoteGlobalLoad = VmMethod(nameof(JsVm.JitNoteGlobalLoad), typeof(CallFrame), typeof(int));
    public static readonly MethodInfo TdzSentinel = VmMethod(nameof(JsVm.JitTdzSentinel));
    public static readonly MethodInfo TdzError = VmMethod(nameof(JsVm.JitTdzError));
    public static readonly MethodInfo ReadUpvalue = VmMethod(nameof(JsVm.JitReadUpvalue), typeof(IReadOnlyList<JsValue>), typeof(int));
    public static readonly MethodInfo UpvalueCell = VmMethod(nameof(JsVm.JitUpvalueCell), typeof(IReadOnlyList<JsValue>), typeof(int));
    public static readonly MethodInfo NewObject = VmMethod(nameof(JsVm.JitNewObject));
    public static readonly MethodInfo NewArray = VmMethod(nameof(JsVm.JitNewArray));
    public static readonly MethodInfo Add = VmMethod(nameof(JsVm.JitAdd), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo ArithBinary = VmMethod(nameof(JsVm.JitArith), typeof(CallFrame), typeof(Bytecode.Opcode), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo ArithUnary = VmMethod(nameof(JsVm.JitArith), typeof(CallFrame), typeof(Bytecode.Opcode), typeof(JsValue));
    public static readonly MethodInfo Compare = VmMethod(nameof(JsVm.JitCompare), typeof(CallFrame), typeof(Bytecode.Opcode), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo CompareBool = VmMethod(nameof(JsVm.JitCompareBool), typeof(CallFrame), typeof(Bytecode.Opcode), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo TypeOf = VmMethod(nameof(JsVm.JitTypeOf), typeof(CallFrame), typeof(JsValue));
    public static readonly MethodInfo Cold = VmMethod(nameof(JsVm.JitCold), typeof(CallFrame), typeof(Bytecode.Opcode), typeof(int), typeof(int), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo ToStringValue = VmMethod(nameof(JsVm.JitToStringValue), typeof(JsValue));
    public static readonly MethodInfo CanCallDirect = VmMethod(nameof(JsVm.JitCanCallDirect), typeof(JsValue));
    public static readonly MethodInfo RentArgs = VmMethod(nameof(JsVm.JitRentArgs), typeof(int));
    public static readonly MethodInfo CallDirect = VmMethod(nameof(JsVm.JitCallDirect), typeof(JsValue), typeof(JsValue), typeof(JsValue[]));
    public static readonly MethodInfo LoadGlobal = VmMethod(nameof(JsVm.JitLoadGlobal), typeof(CallFrame), typeof(int));
    public static readonly MethodInfo LoadGlobalChecked = VmMethod(nameof(JsVm.JitLoadGlobalChecked), typeof(CallFrame), typeof(int));
    public static readonly MethodInfo StoreGlobal = VmMethod(nameof(JsVm.JitStoreGlobal), typeof(CallFrame), typeof(int), typeof(JsValue));
    public static readonly MethodInfo LoadProperty = VmMethod(nameof(JsVm.JitLoadProperty), typeof(CallFrame), typeof(JsValue), typeof(int), typeof(int));
    public static readonly MethodInfo StoreProperty = VmMethod(nameof(JsVm.JitStoreProperty), typeof(CallFrame), typeof(JsValue), typeof(JsValue), typeof(int), typeof(int));
    public static readonly MethodInfo LoadComputed = VmMethod(nameof(JsVm.JitLoadComputed), typeof(JsValue), typeof(JsValue));
    public static readonly MethodInfo StoreComputed = VmMethod(nameof(JsVm.JitStoreComputed), typeof(CallFrame), typeof(JsValue), typeof(JsValue), typeof(JsValue));

    private static MethodInfo VmMethod(string name, params Type[] parameters)
        => Required(typeof(JsVm).GetMethod(name, Instance | Static, parameters));

    private static T Required<T>(T? member)
        where T : MemberInfo
        => member ?? throw new MissingMemberException("A member that compiled loop code uses is missing.");
}
