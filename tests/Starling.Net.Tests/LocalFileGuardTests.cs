// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;
using Starling.Url;

namespace Starling.Net.Tests;

[TestClass]
public sealed class LocalFileGuardTests
{
    private const string SchemeFetch = "https://fetch.spec.whatwg.org/#scheme-fetch";

    private readonly List<string> _reports = [];
    private string _root = string.Empty;
    private string _site = string.Empty;

    [TestInitialize]
    public void CreateFiles()
    {
        _root = Path.Combine(Path.GetTempPath(), $"starling-guard-{Guid.NewGuid():N}");
        _site = Path.Combine(_root, "site");
        Directory.CreateDirectory(Path.Combine(_site, "a", "b"));
        Directory.CreateDirectory(Path.Combine(_root, "outside"));
        File.WriteAllText(Path.Combine(_site, "page.html"), "");
        File.WriteAllText(Path.Combine(_site, "a", "b", "data.txt"), "in-tree");
        File.WriteAllText(Path.Combine(_root, "outside", "secret.txt"), "secret");
    }

    [TestCleanup]
    public void DeleteFiles() => Directory.Delete(_root, recursive: true);

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public async Task A_chain_of_relative_links_that_stays_in_the_tree_reads_the_file()
    {
        Directory.CreateSymbolicLink(Path.Combine(_site, "up"), "a");
        File.CreateSymbolicLink(Path.Combine(_site, "a", "hop.txt"), Path.Combine("..", "up", "b", "data.txt"));

        var read = await Guard(LocalFileAccess.PageDirectory).ReadAsync(FileUrl(_site, "up", "hop.txt"), 1024, CancellationToken.None);

        read.IsOk.Should().BeTrue();
        System.Text.Encoding.UTF8.GetString(read.Value).Should().Be("in-tree");
        _reports.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public async Task A_link_whose_dot_dot_leaves_the_tree_after_the_link_resolves_is_refused()
    {
        // The URL parser removes dot segments, so the path is built by hand.
        // "site/deep/.." names the site lexically, and outside once the link resolves.
        Directory.CreateDirectory(Path.Combine(_root, "outside", "x"));
        Directory.CreateSymbolicLink(Path.Combine(_site, "deep"), Path.Combine(_root, "outside", "x"));
        var deep = FileUrl(_site, "deep");
        var target = deep with { Path = deep.Path + "/../secret.txt" };

        var read = await Guard(LocalFileAccess.PageDirectory).ReadAsync(target, 1024, CancellationToken.None);

        read.IsErr.Should().BeTrue();
        _reports.Should().ContainSingle().Which.Should().EndWith(": the file is outside the page's directory.");
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public async Task A_failed_read_through_a_link_names_the_url_and_not_the_real_path()
    {
        Directory.CreateDirectory(Path.Combine(_site, "hidden-target-dir"));
        File.CreateSymbolicLink(Path.Combine(_site, "alias.txt"), Path.Combine("hidden-target-dir", "missing.txt"));
        var url = FileUrl(_site, "alias.txt");

        var read = await Guard(LocalFileAccess.PageDirectory).ReadAsync(url, 1024, CancellationToken.None);

        read.IsErr.Should().BeTrue();
        read.Error.Should().Contain(url.ToString()).And.NotContain("hidden-target-dir");
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public async Task A_link_loop_is_refused()
    {
        File.CreateSymbolicLink(Path.Combine(_site, "loop-a"), "loop-b");
        File.CreateSymbolicLink(Path.Combine(_site, "loop-b"), "loop-a");

        var read = await Guard(LocalFileAccess.PageDirectory).ReadAsync(FileUrl(_site, "loop-a"), 1024, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        read.IsErr.Should().BeTrue();
        _reports.Should().ContainSingle();
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public async Task A_strict_guard_reads_no_file_for_script_and_reports_the_url()
    {
        var url = FileUrl(_site, "a", "b", "data.txt");

        var read = await Guard(LocalFileAccess.Strict).ReadAsync(url, 1024, CancellationToken.None);

        read.IsErr.Should().BeTrue();
        _reports.Should().Equal($"Blocked loading {url}: cross-origin requests to file: URLs are not allowed from origin 'null'.");
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public void Only_a_file_frame_without_a_sandboxed_origin_inherits_the_grant()
    {
        var guard = Guard(LocalFileAccess.PageDirectory);

        guard.ForNested(FileUrl(_site, "page.html"), sandboxedOrigin: false).Reads.Should().BeOfType<LocalFileReads.Tree>();
        guard.ForNested(FileUrl(_site, "page.html"), sandboxedOrigin: true).Reads.Should().BeOfType<LocalFileReads.EmbedOnly>();
        guard.ForNested(UrlParser.Parse("about:blank").Value, sandboxedOrigin: false).Reads.Should().BeOfType<LocalFileReads.None>();
        guard.ForNested(UrlParser.Parse("blob:null/1").Value, sandboxedOrigin: false).Reads.Should().BeOfType<LocalFileReads.None>();
        guard.ForNested(null, sandboxedOrigin: false).Reads.Should().BeOfType<LocalFileReads.None>();
    }

    [SpecFact]
    [Spec("fetch", SchemeFetch, "4.3")]
    public void A_page_that_is_not_a_file_gets_no_reads_with_the_option()
    {
        LocalFileAccess.PageDirectory.ForTopLevel(UrlParser.Parse("https://example.test/").Value).Should().BeOfType<LocalFileReads.None>();
        LocalFileAccess.PageDirectory.ForTopLevel(UrlParser.Parse("data:text/html,x").Value).Should().BeOfType<LocalFileReads.None>();
    }

    private LocalFileGuard Guard(LocalFileAccess access) =>
        new(access.ForTopLevel(FileUrl(_site, "page.html")), _reports.Add);

    private static global::Starling.Url.Url FileUrl(params string[] parts) => UrlParser.Parse(new Uri(Path.Combine(parts)).AbsoluteUri).Value;
}
