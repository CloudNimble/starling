// SPDX-License-Identifier: Apache-2.0
using Starling.IdlGen.Model;

namespace Starling.IdlGen.Emit;

public sealed partial class InterfaceBindingsEmitter
{
    private string? CallbackType(string name) => group.Callbacks?.Contains(name) == true ? name + "Adapter" : null;

    private string? CallbackConversion(IdlType type, string value)
    {
        if (CallbackType(type.Name) is not { } adapter)
        {
            return null;
        }

        string create = $"new {adapter}(realm, {value})";
        return type.Nullable ? $"({value}.IsNullish ? null : {create})" : create;
    }

    private bool EmitCallbackConstructor(InterfaceImplementation bound, IdlConstructor ctor, string parent, string assign)
    {
        if (!ctor.Arguments.Any(a => CallbackType(a.Type.Name) is not null))
        {
            return false;
        }

        List<string> parameters = ["JsRealm realm"];
        List<string> arguments = ["realm"];
        for (int i = 0; i < ctor.Arguments.Count; i++)
        {
            var arg = ctor.Arguments[i];
            string value = $"IdlMarshal.Argument(args, {i})";
            if (!arg.Optional && !arg.Variadic && CallbackConversion(arg.Type, value) is { } converted)
            {
                parameters.Add($"{ParameterType(bound.Name, arg)} @{arg.Name}");
                arguments.Add(converted);
            }
            else if (arg.Optional && arg.Default?.Kind == IdlDefaultKind.EmptyDictionary && model.Dictionaries.ContainsKey(arg.Type.Name))
            {
                // The escape owns dictionary member access, after callback conversion.
                parameters.Add($"JsValue @{arg.Name}");
                arguments.Add(value);
            }
            else
            {
                throw new InvalidOperationException($"{bound.Name}: unsupported callback constructor argument {arg.Name}.");
            }
        }

        _escapeHatchDeclarations.Add($"private static partial Func<{bound.Implementation}> Construct{bound.Name}({string.Join(", ", parameters)});");
        Line($"        {assign}IdlInterfaces.DefineConstructible<{bound.Implementation}>(realm, \"{bound.Name}\", {parent}, {Required(ctor.Arguments)}, args => Construct{bound.Name}({string.Join(", ", arguments)}));");
        return true;
    }

    private void EmitCallbacks()
    {
        foreach (string name in group.Callbacks ?? [])
        {
            if (model.Callbacks.TryGetValue(name, out var function) && function.ReturnType.Name == "undefined")
            {
                EmitCallback(name, null, function.Arguments, function.ReturnType);
            }
            else if (model.Interfaces.TryGetValue(name, out var iface) && iface.Callback && iface.Inherits is null
                && iface.Members.Where(m => m is not IdlConstant).ToArray() is [IdlOperation { Name: { } method } op])
            {
                EmitCallback(name, method, op.Arguments, op.ReturnType);
            }
            else
            {
                throw new InvalidOperationException($"{name}: expected a void callback function or a single-operation callback interface.");
            }
        }
    }

    private void EmitCallback(string name, string? operation, IReadOnlyList<IdlArgument> args, IdlType result)
    {
        List<string> parameters = [];
        List<string> arguments = [];
        foreach (var arg in args)
        {
            if (arg.Variadic || arg.Optional)
            {
                throw new InvalidOperationException($"{name}.{arg.Name}: callback arguments must be fixed and required.");
            }

            if (operation is null && arg.Type is { Name: "sequence", TypeArgs: [var item] } && model.Interfaces.ContainsKey(item.Name))
            {
                // The record wrapper belongs to the producer; Web IDL creates the sequence array in the callback realm.
                parameters.Add($"JsValue[] @{arg.Name}");
                arguments.Add($"JsValue.Object(new JsArray(callbackRealm, @{arg.Name}))");
            }
            else if (Wrap(arg.Type, $"@{arg.Name}") is { } wrapped)
            {
                parameters.Add($"{ParameterType(name, arg)} @{arg.Name}");
                arguments.Add(wrapped);
            }
            else
            {
                throw new InvalidOperationException($"{name}.{arg.Name}: no callback argument conversion for {arg.Type.Name}.");
            }
        }

        string adapter = operation is null ? "IdlCallbackFunction" : "IdlCallbackInterface";
        Line();
        Line($"    internal sealed class {name}Adapter(JsRealm context, JsValue value) : {adapter}(context, value, \"{name}\")");
        Line("    {");
        string values = $"[{string.Join(", ", arguments)}]";
        if (operation is null)
        {
            parameters.Insert(0, "JsValue thisValue");
            Line($"        internal void InvokeAndReport({string.Join(", ", parameters)})");
            Line("        {");
            Line("            var realm = Realm;");
            Line($"            Report(thisValue, callbackRealm => {values});");
        }
        else
        {
            string conversion = Convert(result, "returned", null) ?? throw new InvalidOperationException($"{name}.{operation}: unsupported callback result {result.Name}.");
            string returnType = ParameterType(name, new IdlArgument { Name = "result", Type = result });
            Line($"        internal {returnType} {Pascal(operation)}({string.Join(", ", parameters)})");
            Line("        {");
            Line("            var realm = Realm;");
            Line($"            return CallOperation(\"{operation}\", {values}, static (realm, returned) => {conversion});");
        }
        Line("        }");
        Line("    }");
    }
}
