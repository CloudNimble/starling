// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("url", "https://url.spec.whatwg.org/#urlutils-members", "6.1 URL class")]
public sealed class UrlInterfaceTests
{
    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    public void Username_and_password_read_and_write_the_userinfo()
    {
        Run("""
            var u = new URL('https://user:pa%20ss@example.test:8080/p?q=1#h');
            log([u.username, u.password, u.host, u.href].join('|'));
            u.username = 'a b'; u.password = 'c@d';
            log(u.href);
            u.password = '';
            log(u.href);
            var file = new URL('file:///tmp/x');
            file.username = 'nope'; file.port = '1';
            var mail = new URL('mailto:a@b.test');
            mail.password = 'nope';
            log([file.href, mail.href, mail.username].join('|'));
            """).Should().Equal(
                "user|pa%20ss|example.test:8080|https://user:pa%20ss@example.test:8080/p?q=1#h",
                "https://a%20b:c%40d@example.test:8080/p?q=1#h",
                "https://a%20b@example.test:8080/p?q=1#h",
                "file:///tmp/x|mailto:a@b.test|");
    }

    [SpecFact]
    public void Parsing_follows_the_url_standard_instead_of_the_platform_uri_parser()
    {
        Run("""
            log([URL.canParse('https://ex ample.test/'), URL.canParse('//x', 'https://a.test/'), URL.canParse('a', 'about:blank'), URL.parse('a:b') && URL.parse('a:b').href].join('|'));
            var u = new URL('HTTPS://EXAMPLE.test:443/a/../b?x#y');
            log([u.href, u.port, u.pathname, u.search, u.hash].join('|'));
            log(code(function () { new URL('http://[::1'); }) + ' ' + code(function () { u.href = 'nope'; }) + ' ' + u.href);
            u.searchParams.append('z', '1 2');
            log(u.search);
            u.search = '';
            log([u.href, u.searchParams.size].join('|'));
            """).Should().Equal(
                "false|true|false|a:b",
                "https://example.test/b?x#y||/b|?x|#y",
                "TypeError TypeError https://example.test/b?x#y",
                "?x=&z=1+2",
                "https://example.test/b#y|0");
    }
}
