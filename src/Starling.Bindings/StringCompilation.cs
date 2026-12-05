// SPDX-License-Identifier: Apache-2.0
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Starling.Js.Runtime;
using Starling.Net.Csp;

namespace Starling.Bindings;

/// <summary>
/// CSP §4.4.1 "EnsureCSPDoesNotBlockStringCompilation", with its Trusted Types
/// steps, and §4.5.1 "EnsureCSPDoesNotBlockWasmByteCompilation" for one realm.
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
        realm.HostEnsureCanCompileStrings = compilation =>
        {
            var list = policies();
            if (list.IsEmpty)
            {
                return;
            }

            if (compilation is { Type: not StringCompilationType.Timer, Trusted: false })
            {
                EnsureTrustedScript(realm, compilation);
            }

            var verdict = list.CheckEval(compilation.Code);
            report(verdict.Violations);
            if (verdict.Blocked)
            {
                throw new JsThrow(realm.NewEvalError(
                    "Refused to evaluate a string as JavaScript because 'unsafe-eval' is not an allowed source of script."));
            }
        };
    }

    // CSP §4.4.1 step 2: a string that is not a TrustedScript passes the
    // TrustedScript check, which must leave it as it is.
    private static void EnsureTrustedScript(JsRealm realm, StringCompilationRequest compilation)
    {
        if (TrustedTypeSinks.FactoryOf(realm) is not { } factory)
        {
            return;
        }

        var sink = compilation.Type == StringCompilationType.Function ? "Function" : "eval";
        string? compliant;
        try
        {
            compliant = factory.CompliantString(Js.Hosting.TrustedTypeKind.Script, compilation.Code, sink);
        }
        catch (JsThrow)
        {
            compliant = null;
        }

        if (!string.Equals(compliant, compilation.Code, StringComparison.Ordinal))
        {
            throw new JsThrow(realm.NewEvalError(
                $"Refused to evaluate a string as JavaScript because this document requires 'TrustedScript' assignment for '{sink}'."));
        }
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
