// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net;

/// <summary>File API <c>FileList</c>. A list over a live source, such as a
/// drag data store, shows that source's files at each read.</summary>
public sealed class WebFileList
{
    private readonly Func<IReadOnlyList<WebFile>> _files;

    private WebFileList(Func<IReadOnlyList<WebFile>> files)
    {
        _files = files;
    }

    public static WebFileList Of(IReadOnlyList<WebFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        WebFile[] copy = [.. files];
        return new WebFileList(() => copy);
    }

    public static WebFileList Live(Func<IReadOnlyList<WebFile>> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new WebFileList(files);
    }

    public int Length => _files().Count;

    /// <summary>The file at <paramref name="index"/>, or null past the end.</summary>
    public WebFile? Item(int index)
    {
        var files = _files();
        return (uint)index < (uint)files.Count ? files[index] : null;
    }

    /// <summary>The files in order, as they are now.</summary>
    public IReadOnlyList<WebFile> Files => [.. _files()];
}
