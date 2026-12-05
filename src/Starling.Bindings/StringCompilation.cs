// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Runtime;
using Starling.Net.Csp;

namespace Starling.Bindings;

/// <summary>
/// CSP §4.4.1 "EnsureCSPDoesNotBlockStringCompilation" and §4.5.1
/// "EnsureCSPDoesNotBlockWasmByteCompilation" for one realm.
/// </summary>
internal static class StringCompilation
{
    private static readonly ConditionalWeakTable<JsRealm, Func<CspList>> Policies = [];

    /// <summary>Makes <paramref name="realm"/> check <c>eval</c>, dynamic
    /// functions, string timers and WebAssembly compilation against <paramref name="policies"/>.</summary>
    public static void Install(JsRealm realm, Func<CspList> policies)
    {
        Policies.AddOrUpdate(realm, policies);
        realm.HostEnsureCanCompileStrings = code =>
        {
            var list = policies();
            if (list.IsEmpty)
            {
                return;
            }

            if (list.CheckEval(code, list.RequiresTrustedTypesForScript).Blocked)
            {
                throw new JsThrow(realm.NewEvalError(
                    "Refused to evaluate a string as JavaScript because 'unsafe-eval' is not an allowed source of script."));
            }
        };
    }

    /// <summary>Whether <paramref name="realm"/> may compile WebAssembly bytes.</summary>
    public static bool AllowsWasm(JsRealm realm) =>
        !Policies.TryGetValue(realm, out var policies) || policies() is not { IsEmpty: false } list || !list.CheckWasm().Blocked;
}
