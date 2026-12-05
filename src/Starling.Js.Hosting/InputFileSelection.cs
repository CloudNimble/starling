// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net;

namespace Starling.Js.Hosting;

/// <summary>The selected files of <c>input type=file</c> elements. Starling
/// has no file picker, so a list changes only when script assigns
/// <c>input.files</c>.</summary>
public static class InputFileSelection
{
    private static readonly ConditionalWeakTable<Element, WebFileList> Selected = [];

    /// <summary>True when the <c>input</c> element is in the File Upload state.</summary>
    public static bool IsFileUpload(Element input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return HtmlInputTypes.TypeOf(input) == "file";
    }

    /// <summary>The element's selected files: the same list until script assigns another.</summary>
    public static WebFileList Files(Element element) => Selected.GetValue(element, static _ => WebFileList.Of([]));

    public static void SetFiles(Element element, WebFileList files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Selected.AddOrUpdate(element, files);
    }
}
