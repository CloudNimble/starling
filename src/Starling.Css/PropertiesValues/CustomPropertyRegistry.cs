// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.PropertiesValues;

public sealed class CustomPropertyRegistry
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    /// <summary>Returns null on success, otherwise the descriptor error.</summary>
    public string? Register(string? name, string syntax, bool hasInherits, string? initial)
    {
        if (name is null || !name.StartsWith("--", StringComparison.Ordinal))
        {
            return "@property name must start with --";
        }

        if (!hasInherits)
        {
            return "registerProperty requires an 'inherits' flag";
        }

        if (syntax.Trim() != "*" && string.IsNullOrEmpty(initial))
        {
            return "initialValue is required for a non-universal syntax";
        }

        return _names.Add(name) ? null : $"property {name} is already registered";
    }
}
