// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>HTML §7.1.5 sandboxing flags. Each member names one flag of a
/// <see cref="SandboxingFlagSet"/>.</summary>
public enum SandboxingFlag
{
    Unknown = 0,
    Navigation = 1,
    AuxiliaryNavigation = 2,
    TopLevelNavigationWithoutUserActivation = 3,
    TopLevelNavigationWithUserActivation = 4,
    Origin = 5,
    Forms = 6,
    PointerLock = 7,
    Scripts = 8,
    AutomaticFeatures = 9,
    DocumentDomain = 10,
    PropagatesToAuxiliaryBrowsingContexts = 11,
    Modals = 12,
    OrientationLock = 13,
    Presentation = 14,
    Downloads = 15,
    CustomProtocolsNavigation = 16,
}

/// <summary>HTML §7.1.5 sandboxing flag set: the restrictions on a document.
/// The empty set restricts nothing. Sets only grow by <see cref="Union"/>.</summary>
public readonly record struct SandboxingFlagSet
{
    private readonly int _bits;

    private SandboxingFlagSet(int bits) => _bits = bits;

    /// <summary>The set with no flags.</summary>
    public static SandboxingFlagSet None => default;

    public bool IsEmpty => _bits == 0;

    public bool Has(SandboxingFlag flag) => flag != SandboxingFlag.Unknown && (_bits & Bit(flag)) != 0;

    public SandboxingFlagSet Union(SandboxingFlagSet other) => new(_bits | other._bits);

    /// <summary>HTML "parse a sandboxing directive". Tokens split on ASCII
    /// whitespace and match the keywords ASCII case-insensitively; unknown
    /// tokens are ignored. An empty value sets every flag.</summary>
    public static SandboxingFlagSet Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var allowed = Allowances.None;
        var rest = value.AsSpan();
        while (true)
        {
            var start = 0;
            while (start < rest.Length && IsAsciiWhitespace(rest[start]))
            {
                start++;
            }

            if (start == rest.Length)
            {
                break;
            }

            var end = start;
            while (end < rest.Length && !IsAsciiWhitespace(rest[end]))
            {
                end++;
            }

            allowed |= Keyword(rest[start..end]);
            rest = rest[end..];
        }

        var bits = Bit(SandboxingFlag.Navigation) | Bit(SandboxingFlag.DocumentDomain);
        bits |= Unless(allowed, Allowances.Popups, SandboxingFlag.AuxiliaryNavigation);
        bits |= Unless(allowed, Allowances.TopNavigation, SandboxingFlag.TopLevelNavigationWithoutUserActivation);
        bits |= Unless(allowed, Allowances.TopNavigation | Allowances.TopNavigationByUserActivation, SandboxingFlag.TopLevelNavigationWithUserActivation);
        bits |= Unless(allowed, Allowances.SameOrigin, SandboxingFlag.Origin);
        bits |= Unless(allowed, Allowances.Forms, SandboxingFlag.Forms);
        bits |= Unless(allowed, Allowances.PointerLock, SandboxingFlag.PointerLock);
        bits |= Unless(allowed, Allowances.Scripts, SandboxingFlag.Scripts);
        bits |= Unless(allowed, Allowances.Scripts, SandboxingFlag.AutomaticFeatures);
        bits |= Unless(allowed, Allowances.PopupsToEscapeSandbox, SandboxingFlag.PropagatesToAuxiliaryBrowsingContexts);
        bits |= Unless(allowed, Allowances.Modals, SandboxingFlag.Modals);
        bits |= Unless(allowed, Allowances.OrientationLock, SandboxingFlag.OrientationLock);
        bits |= Unless(allowed, Allowances.Presentation, SandboxingFlag.Presentation);
        bits |= Unless(allowed, Allowances.Downloads, SandboxingFlag.Downloads);
        bits |= Unless(allowed, Allowances.TopNavigationToCustomProtocols | Allowances.Popups | Allowances.TopNavigation,
            SandboxingFlag.CustomProtocolsNavigation);
        return new SandboxingFlagSet(bits);
    }

    private static int Bit(SandboxingFlag flag) => 1 << (int)flag;

    private static int Unless(Allowances allowed, Allowances any, SandboxingFlag flag) => (allowed & any) == 0 ? Bit(flag) : 0;

    private static bool IsAsciiWhitespace(char c) => c is ' ' or '\t' or '\n' or '\f' or '\r';

    private static Allowances Keyword(ReadOnlySpan<char> token)
    {
        foreach (var (keyword, allowance) in Keywords)
        {
            if (token.Equals(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return allowance;
            }
        }

        return Allowances.None;
    }

    private static readonly (string Keyword, Allowances Allowance)[] Keywords =
    [
        ("allow-downloads", Allowances.Downloads),
        ("allow-forms", Allowances.Forms),
        ("allow-modals", Allowances.Modals),
        ("allow-orientation-lock", Allowances.OrientationLock),
        ("allow-pointer-lock", Allowances.PointerLock),
        ("allow-popups", Allowances.Popups),
        ("allow-popups-to-escape-sandbox", Allowances.PopupsToEscapeSandbox),
        ("allow-presentation", Allowances.Presentation),
        ("allow-same-origin", Allowances.SameOrigin),
        ("allow-scripts", Allowances.Scripts),
        ("allow-top-navigation", Allowances.TopNavigation),
        ("allow-top-navigation-by-user-activation", Allowances.TopNavigationByUserActivation),
        ("allow-top-navigation-to-custom-protocols", Allowances.TopNavigationToCustomProtocols),
    ];

    [Flags]
    private enum Allowances
    {
        None = 0,
        Downloads = 1 << 0,
        Forms = 1 << 1,
        Modals = 1 << 2,
        OrientationLock = 1 << 3,
        PointerLock = 1 << 4,
        Popups = 1 << 5,
        PopupsToEscapeSandbox = 1 << 6,
        Presentation = 1 << 7,
        SameOrigin = 1 << 8,
        Scripts = 1 << 9,
        TopNavigation = 1 << 10,
        TopNavigationByUserActivation = 1 << 11,
        TopNavigationToCustomProtocols = 1 << 12,
    }
}
