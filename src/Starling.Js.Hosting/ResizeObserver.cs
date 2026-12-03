// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting;

public enum ResizeBox
{
    Content, Border, DevicePixelContent
}

public sealed class ResizeObserver
{
    private readonly Dictionary<Element, ResizeBox> _targets = new();
    public void Observe(Element target, ResizeBox box) => _targets[target] = box;
    public void Unobserve(Element target) => _targets.Remove(target);
    public void Disconnect() => _targets.Clear();
}
