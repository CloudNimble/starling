// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.Http;
using Starling.Spec;
using Starling.Url;

namespace Starling.Net.Tests;

[TestClass]
public sealed class BlobUrlStoreTests
{
    private const string Store = "https://w3c.github.io/FileAPI/#BlobURLStore";
    private const string StoreSection = "8.2 Model";
    private const string BlobFetch = "https://fetch.spec.whatwg.org/#scheme-fetch";
    private static readonly Origin PageOrigin = Starling.Url.Origin.Of(UrlParser.Parse("https://page.test").Value);

    [SpecFact]
    [Spec("FileAPI", Store, StoreSection)]
    public void An_added_URL_resolves_with_or_without_a_fragment_until_revoked()
    {
        var store = new BlobUrlStore();
        var blob = new WebBlob(new byte[] { 1, 2 }, "");
        string url = store.Add(blob, PageOrigin, new object());

        url.Should().StartWith("blob:https://page.test/");
        store.Resolve(Parse(url))!.Blob.Should().BeSameAs(blob);
        store.Resolve(Parse(url + "#part"))!.Origin.Should().Be(PageOrigin);

        store.Revoke(url, PageOrigin);

        store.Resolve(Parse(url)).Should().BeNull();
    }

    [SpecFact]
    [Spec("FileAPI", "https://w3c.github.io/FileAPI/#dfn-revokeObjectURL", "8.3.2 revokeObjectURL")]
    public void Revoke_ignores_another_origin_and_a_URL_with_a_fragment()
    {
        var store = new BlobUrlStore();
        string url = store.Add(new WebBlob(ReadOnlyMemory<byte>.Empty, ""), PageOrigin, new object());

        store.Revoke(url, Starling.Url.Origin.Of(UrlParser.Parse("https://other.test").Value));
        store.Revoke(url + "#x", PageOrigin);
        store.Revoke("not a url", PageOrigin);

        store.Resolve(Parse(url)).Should().NotBeNull();
    }

    [SpecFact]
    [Spec("FileAPI", Store, StoreSection)]
    public void RevokeAll_removes_only_the_owner_entries()
    {
        var store = new BlobUrlStore();
        object page = new(), other = new();
        string mine = store.Add(new WebBlob(ReadOnlyMemory<byte>.Empty, ""), PageOrigin, page);
        string theirs = store.Add(new WebBlob(ReadOnlyMemory<byte>.Empty, ""), PageOrigin, other);

        store.RevokeAll(page);

        store.Resolve(Parse(mine)).Should().BeNull();
        store.Resolve(Parse(theirs)).Should().NotBeNull();
    }

    [SpecFact]
    [Spec("fetch", BlobFetch, "4.2 Scheme fetch")]
    public async Task The_client_answers_a_blob_URL_from_its_store_for_GET_only()
    {
        using var client = new StarlingHttpClient();
        string url = client.BlobUrls.Add(new WebBlob("abc"u8.ToArray(), "text/csv"), PageOrigin, new object());

        var response = await client.GetAsync(url);
        var post = await client.SendAsync(new HttpRequest("POST", Parse(url)));
        var missing = await client.GetAsync("blob:https://page.test/00000000-0000-0000-0000-000000000000");

        response.IsOk.Should().BeTrue();
        response.Value.StatusCode.Should().Be(200);
        response.Value.Headers.GetFirst("Content-Type").Should().Be("text/csv");
        response.Value.Headers.GetFirst("Content-Length").Should().Be("3");
        response.Value.Body.ToArray().Should().Equal("abc"u8.ToArray());
        post.Error.Should().Be(NetworkError.BlobUnavailable);
        missing.Error.Should().Be(NetworkError.BlobUnavailable);
    }

    [SpecFact]
    [Spec("fetch", BlobFetch, "4.2 Scheme fetch")]
    public async Task A_request_keeps_the_entry_it_resolved_after_a_revoke()
    {
        using var client = new StarlingHttpClient();
        string url = client.BlobUrls.Add(new WebBlob("kept"u8.ToArray(), ""), PageOrigin, new object());
        var request = HttpRequest.Get(Parse(url)).WithBlobUrlEntry(client.BlobUrls.Resolve(Parse(url))!);
        client.BlobUrls.Revoke(url, PageOrigin);

        var response = await client.SendAsync(request);

        response.Value.Body.ToArray().Should().Equal("kept"u8.ToArray());
    }

    private static Url.Url Parse(string url) => UrlParser.Parse(url).Value;
}
