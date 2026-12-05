// SPDX-License-Identifier: Apache-2.0
using System.Collections.Immutable;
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
    private static readonly ConditionalWeakTable<JsRealm, Registration> Registrations = [];

    private sealed record Registration(Func<CspList> Policies, Action<ImmutableArray<CspViolation>> Report);

    /// <summary>Makes <paramref name="realm"/> check <c>eval</c>, dynamic
    /// functions, string timers and WebAssembly compilation against
    /// <paramref name="policies"/>, and pass violations to <paramref name="report"/>.</summary>
    public static void Install(JsRealm realm, Func<CspList> policies, Action<ImmutableArray<CspViolation>> report)
    {
        Registrations.AddOrUpdate(realm, new Registration(policies, report));
        realm.HostEnsureCanCompileStrings = code =>
        {
            var list = policies();
            if (list.IsEmpty)
            {
                return;
            }

            var verdict = list.CheckEval(code, list.RequiresTrustedTypesForScript);
            report(verdict.Violations);
            if (verdict.Blocked)
            {
                throw new JsThrow(realm.NewEvalError(
                    "Refused to evaluate a string as JavaScript because 'unsafe-eval' is not an allowed source of script."));
            }
        };
    }

    /// <summary>Whether <paramref name="realm"/> may compile WebAssembly bytes.</summary>
    public static bool AllowsWasm(JsRealm realm)
    {
        if (!Registrations.TryGetValue(realm, out var registration) || registration.Policies() is not { IsEmpty: false } list)
        {
            return true;
        }

        var verdict = list.CheckWasm();
        registration.Report(verdict.Violations);
        return !verdict.Blocked;
    }
}
