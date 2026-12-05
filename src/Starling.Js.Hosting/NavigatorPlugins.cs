// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>HTML "PDF viewing support" PluginArray. It holds the PDF viewer plugin objects when the
/// user agent supports PDF viewing, and is empty otherwise.</summary>
public sealed class PluginArray(IReadOnlyList<Plugin> plugins)
{
    public int Length => plugins.Count;

    public Plugin? Item(int index) => (uint)index < (uint)plugins.Count ? plugins[index] : null;

    public Plugin? NamedItem(string name) => plugins.FirstOrDefault(p => p.Name == name);

    public IEnumerable<string> SupportedNames => plugins.Select(p => p.Name);

    /// <summary>The list is fixed, so there is nothing to reload.</summary>
    public void Refresh()
    {
    }
}

/// <summary>HTML MimeTypeArray.</summary>
public sealed class MimeTypeArray(IReadOnlyList<MimeType> mimeTypes)
{
    public int Length => mimeTypes.Count;

    public MimeType? Item(int index) => (uint)index < (uint)mimeTypes.Count ? mimeTypes[index] : null;

    public MimeType? NamedItem(string name) => mimeTypes.FirstOrDefault(m => m.Type == name);

    public IEnumerable<string> SupportedNames => mimeTypes.Select(m => m.Type);
}

/// <summary>HTML Plugin: a named plugin and the MIME types it handles.</summary>
public sealed class Plugin(string name, IReadOnlyList<MimeType> mimeTypes)
{
    public string Name { get; } = name;

    public string Description => "Portable Document Format";

    public string Filename => "internal-pdf-viewer";

    public int Length => mimeTypes.Count;

    public MimeType? Item(int index) => (uint)index < (uint)mimeTypes.Count ? mimeTypes[index] : null;

    public MimeType? NamedItem(string name) => mimeTypes.FirstOrDefault(m => m.Type == name);

    public IEnumerable<string> SupportedNames => mimeTypes.Select(m => m.Type);
}

/// <summary>HTML MimeType.</summary>
public sealed class MimeType(string type, Plugin enabledPlugin)
{
    public string Type { get; } = type;

    public string Description => "Portable Document Format";

    public string Suffixes => "pdf";

    public Plugin EnabledPlugin { get; } = enabledPlugin;
}
