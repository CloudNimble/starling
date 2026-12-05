// SPDX-License-Identifier: Apache-2.0
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Js.Hosting.Workers;

/// <summary>HTML §10.3.2 <c>WorkerLocation</c>: the parts of the worker
/// global scope's URL, which never changes.</summary>
public sealed class WorkerLocation(StarlingUrl url)
{
    public string Href { get; } = url.ToString();
    public string Origin { get; } = UrlComponents.SerializedOrigin(url);
    public string Protocol { get; } = UrlComponents.Protocol(url);
    public string Host { get; } = UrlComponents.Host(url);
    public string Hostname { get; } = url.Host ?? "";
    public string Port { get; } = UrlComponents.Port(url);
    public string Pathname { get; } = url.Path;
    public string Search { get; } = UrlComponents.Search(url);
    public string Hash { get; } = UrlComponents.Hash(url);
}
