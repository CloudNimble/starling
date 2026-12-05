// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Script-level behavior of <c>crypto.subtle</c> and <c>CryptoKey</c>.</summary>
[TestClass]
[Spec("webcrypto", "https://w3c.github.io/webcrypto/#subtlecrypto-interface", "14")]
public sealed class SubtleCryptoBindingTests
{
    private const string Helpers = """
        function hex(buffer) {
            return Array.from(new Uint8Array(buffer), function (b) { return b.toString(16).padStart(2, '0'); }).join('');
        }
        function bytes(text) { return new TextEncoder().encode(text); }
        function fail(e) { log('error:' + (e && e.name) + ':' + (e instanceof DOMException)); }
        function fromHex(text) { return new Uint8Array(text.match(/../g).map(function (h) { return parseInt(h, 16); })); }
        function b64u(text) {
            return btoa(String.fromCharCode.apply(null, fromHex(text))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
        }
        """;

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-digest", "14.3.5")]
    public void Digest_matches_the_RFC_6234_abc_vector_and_normalizes_names()
    {
        // RFC 6234 §8.5 test 1: SHA-256("abc").
        var log = Run("""
            Promise.all([
                crypto.subtle.digest('SHA-256', bytes('abc')),
                crypto.subtle.digest({ name: 'sha-256' }, bytes('abc').buffer),
            ]).then(function (r) { log(hex(r[0])); log(hex(r[1])); }, fail);
            """);

        log.Should().Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#algorithm-normalization-normalize-an-algorithm", "18.4.4")]
    public void Errors_reject_the_promise_instead_of_throwing()
    {
        var log = Run("""
            var calls = [
                function () { return crypto.subtle.digest('MD5', bytes('abc')); },
                function () { return crypto.subtle.digest({}, bytes('abc')); },
                function () { return crypto.subtle.digest('SHA-256'); },
                function () { return crypto.subtle.digest.call({}, 'SHA-256', bytes('abc')); },
                function () { return crypto.subtle.generateKey({ name: 'AES-GCM', length: 1e10 }, true, ['encrypt']); },
                function () { return crypto.subtle.generateKey({ name: 'AES-GCM', length: 128 }, true, ['bogus']); },
                function () { return crypto.subtle.generateKey({ name: 'AES-GCM', length: 128 }, true, ['sign']); },
                function () { return crypto.subtle.importKey('jwk', bytes('x'), 'AES-GCM', true, ['encrypt']); },
                function () { return crypto.subtle.importKey('raw', { kty: 'oct' }, 'AES-GCM', true, ['encrypt']); },
                function () { return crypto.subtle.importKey('raw', new Uint8Array(5), 'AES-GCM', true, ['encrypt']); },
            ];
            var chain = Promise.resolve();
            calls.forEach(function (call) {
                chain = chain.then(function () {
                    var p;
                    try { p = call(); } catch (e) { log('threw'); return; }
                    return p.then(function () { log('resolved'); }, fail);
                });
            });
            """);

        log.Should().Equal(
            "error:NotSupportedError:true",
            "error:TypeError:false",
            "error:TypeError:false",
            "error:TypeError:false",
            "error:TypeError:false",
            "error:TypeError:false",
            "error:SyntaxError:true",
            "error:TypeError:false",
            "error:TypeError:false",
            "error:DataError:true");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "29.6")]
    public void Hmac_import_signs_the_RFC_4231_case_2_vector_and_exposes_key_slots()
    {
        // RFC 4231 §4.3, test case 2 (key "Jefe").
        var log = Run("""
            crypto.subtle.importKey('raw', bytes('Jefe'), { name: 'HMAC', hash: 'SHA-256' }, false, ['verify', 'sign', 'sign'])
                .then(function (key) {
                    log(key instanceof CryptoKey);
                    log(key.type + ',' + key.extractable);
                    log(JSON.stringify(key.algorithm));
                    log(key.usages.join('+'));
                    log(key.algorithm === key.algorithm && key.usages === key.usages);
                    return crypto.subtle.sign('HMAC', key, bytes('what do ya want for nothing?')).then(function (signature) {
                        log(hex(signature));
                        return crypto.subtle.verify('HMAC', key, signature, bytes('what do ya want for nothing?'));
                    }).then(function (ok) {
                        log(ok);
                        return crypto.subtle.exportKey('raw', key);
                    });
                })
                .then(function () { log('exported'); }, fail);
            """);

        log.Should().Equal(
            "true",
            "secret,false",
            """{"name":"HMAC","hash":{"name":"SHA-256"},"length":32}""",
            "sign+verify",
            "true",
            "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843",
            "true",
            "error:InvalidAccessError:true");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdsa-operations", "23.7")]
    public void Generated_ecdsa_pair_signs_verifies_and_exports_jwk()
    {
        var log = Run("""
            crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-384' }, false, ['sign', 'verify'])
                .then(function (pair) {
                    log(Object.keys(pair).join());
                    log(pair.publicKey.usages.join() + '|' + pair.privateKey.usages.join());
                    log(pair.publicKey.extractable + ',' + pair.privateKey.extractable);
                    log(JSON.stringify(pair.publicKey.algorithm));
                    var params = { name: 'ECDSA', hash: 'SHA-384' };
                    return crypto.subtle.sign(params, pair.privateKey, bytes('m')).then(function (signature) {
                        log(signature.byteLength);
                        return crypto.subtle.verify(params, pair.publicKey, signature, bytes('m'));
                    }).then(function (ok) {
                        log(ok);
                        return crypto.subtle.exportKey('jwk', pair.publicKey);
                    }).then(function (jwk) {
                        log(Object.keys(jwk).join());
                        log(jwk.kty + ',' + jwk.crv + ',' + jwk.key_ops.join());
                    });
                })
                .catch(fail);
            """);

        log.Should().Equal(
            "privateKey,publicKey",
            "verify|sign",
            "true,false",
            """{"name":"ECDSA","namedCurve":"P-384"}""",
            "96",
            "true",
            "crv,ext,key_ops,kty,x,y",
            "EC,P-384,verify");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-keygen", "20.5")]
    public void Rsa_algorithm_exposes_public_exponent_as_a_Uint8Array()
    {
        var log = Run("""
            crypto.subtle.generateKey(
                { name: 'RSA-OAEP', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' },
                true, ['encrypt', 'decrypt'])
                .then(function (pair) {
                    var algorithm = pair.privateKey.algorithm;
                    log(Object.keys(algorithm).join());
                    log(algorithm.publicExponent instanceof Uint8Array);
                    log(algorithm.hash.name + ',' + algorithm.modulusLength);
                    return crypto.subtle.encrypt('RSA-OAEP', pair.publicKey, bytes('secret')).then(function (ct) {
                        return crypto.subtle.decrypt({ name: 'RSA-OAEP' }, pair.privateKey, ct);
                    });
                })
                .then(function (pt) { log(new TextDecoder().decode(pt)); }, fail);
            """);

        log.Should().Equal("name,modulusLength,publicExponent,hash", "true", "SHA-256,2048", "secret");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-wrapKey", "14.3.11")]
    public void Wrap_key_with_aes_kw_matches_RFC_3394_4_1_and_unwraps()
    {
        // RFC 3394 §4.1: wrap 128 bits of key data with a 128-bit KEK.
        var log = Run("""
            var kekBytes = fromHex('000102030405060708090A0B0C0D0E0F');
            var keyBytes = fromHex('00112233445566778899AABBCCDDEEFF');
            Promise.all([
                crypto.subtle.importKey('raw', kekBytes, 'AES-KW', false, ['wrapKey', 'unwrapKey']),
                crypto.subtle.importKey('raw', keyBytes, 'AES-CBC', true, ['encrypt']),
            ]).then(function (keys) {
                return crypto.subtle.wrapKey('raw', keys[1], keys[0], 'AES-KW').then(function (wrapped) {
                    log(hex(wrapped));
                    return crypto.subtle.unwrapKey('raw', wrapped, keys[0], { name: 'AES-KW' }, 'AES-GCM', true, ['decrypt']);
                });
            }).then(function (key) {
                log(key.algorithm.name + ',' + key.algorithm.length + ',' + key.usages.join());
                return crypto.subtle.exportKey('raw', key);
            }).then(function (raw) { log(hex(raw)); }, fail);
            """);

        log.Should().Equal(
            "1fa68b0a8112b447aef34bd8fb5a7b829d3e862371d2cfe5",
            "AES-GCM,128,decrypt",
            "00112233445566778899aabbccddeeff");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-digest", "14.3.5")]
    public void Data_is_copied_after_the_algorithm_is_normalized()
    {
        // RFC 6234 §8.5 test 1: SHA-256("abc"). The name getter rewrites the data before the copy.
        var log = Run("""
            var data = bytes('xyz');
            var algorithm = { get name() { data.set(bytes('abc')); return 'SHA-256'; } };
            crypto.subtle.digest(algorithm, data).then(function (r) { log(hex(r)); }, fail);
            """);

        log.Should().Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-deriveBits", "14.3.8")]
    public void Derive_bits_matches_the_RFC_6070_RFC_5869_and_RFC_5903_vectors()
    {
        var log = Run("""
            var pbkdf2 = crypto.subtle.importKey('raw', bytes('password'), 'PBKDF2', false, ['deriveBits']).then(function (key) {
                // RFC 6070 §2, c = 1.
                return crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-1', salt: bytes('salt'), iterations: 1 }, key, 160);
            });
            var hkdf = crypto.subtle.importKey('raw', fromHex('0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b'), 'HKDF', false, ['deriveBits'])
                .then(function (key) {
                    // RFC 5869 A.1.
                    return crypto.subtle.deriveBits({ name: 'HKDF', hash: 'SHA-256', salt: fromHex('000102030405060708090a0b0c'),
                        info: fromHex('f0f1f2f3f4f5f6f7f8f9') }, key, 336);
                });
            // RFC 5903 §8.1.
            var ecdh = Promise.all([
                crypto.subtle.importKey('jwk', { kty: 'EC', crv: 'P-256',
                    x: b64u('dad0b65394221cf9b051e1feca5787d098dfe637fc90b9ef945d0c3772581180'),
                    y: b64u('5271a0461cdb8252d61f1c456fa3e59ab1f45b33accf5f58389e0577b8990bb3'),
                    d: b64u('c88f01f510d9ac3f70a292daa2316de544e9aab8afe84049c62a9c57862d1433') },
                    { name: 'ECDH', namedCurve: 'P-256' }, false, ['deriveBits']),
                crypto.subtle.importKey('raw', fromHex('04d12dfb5289c8d4f81208b70270398c342296970a0bccb74c736fc7554494bf63'
                    + '56fbf3ca366cc23e8157854c13c58d6aac23f046ada30f8353e74f33039872ab'),
                    { name: 'ECDH', namedCurve: 'P-256' }, true, []),
            ]).then(function (keys) {
                return crypto.subtle.deriveBits({ name: 'ECDH', public: keys[1] }, keys[0], null);
            });
            Promise.all([pbkdf2, hkdf, ecdh]).then(function (r) { r.forEach(function (b) { log(hex(b)); }); }, fail);
            """);

        log.Should().Equal(
            "0c60c80f961f0e71f3a9b524af6012062fe037a6",
            "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865",
            "d6840f6b42f6edafd13116e0e12565202fef8e9ece7dce03812464d04b9442de");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-deriveKey", "14.3.7")]
    public void Derive_key_builds_keys_from_the_derived_key_type()
    {
        var log = Run("""
            crypto.subtle.importKey('raw', bytes('password'), 'PBKDF2', false, ['deriveKey']).then(function (base) {
                var params = { name: 'PBKDF2', hash: 'SHA-256', salt: bytes('salt'), iterations: 2 };
                return Promise.all([
                    crypto.subtle.deriveKey(params, base, { name: 'AES-GCM', length: 256 }, true, ['encrypt']),
                    crypto.subtle.deriveKey(params, base, { name: 'HMAC', hash: 'SHA-384' }, false, ['sign']),
                    crypto.subtle.deriveKey(params, base, 'HKDF', false, ['deriveBits']).then(function () { log('unexpected'); }, fail),
                ]);
            }).then(function (keys) {
                log(JSON.stringify(keys[0].algorithm) + ' ' + keys[0].usages.join());
                log(JSON.stringify(keys[1].algorithm));
            }, fail);
            """);

        // HKDF has no key length, and PBKDF2 needs one.
        log.Should().Equal(
            "error:OperationError:true",
            """{"name":"AES-GCM","length":256} encrypt""",
            """{"name":"HMAC","hash":{"name":"SHA-384"},"length":1024}""");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-gcm-operations", "27.4.1")]
    public void Aes_gcm_encrypt_matches_test_case_4_with_a_truncated_tag()
    {
        // McGrew and Viega, "The Galois/Counter Mode of Operation", test case 4. A 96-bit tag is the leftmost 12 bytes.
        var log = Run("""
            crypto.subtle.importKey('raw', fromHex('feffe9928665731c6d6a8f9467308308'), { name: 'aes-gcm' }, false, ['encrypt', 'decrypt'])
                .then(function (key) {
                    var params = { name: 'AES-GCM', iv: fromHex('cafebabefacedbaddecaf888'),
                        additionalData: fromHex('feedfacedeadbeeffeedfacedeadbeefabaddad2'), tagLength: 96 };
                    var plaintext = fromHex('d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a72'
                        + '1c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39');
                    return crypto.subtle.encrypt(params, key, plaintext).then(function (ct) {
                        log(hex(ct).slice(0, 120));
                        log(hex(ct).slice(120));
                        return crypto.subtle.decrypt(params, key, ct);
                    }).then(function (pt) {
                        log(hex(pt) === hex(plaintext));
                    });
                }).catch(fail);
            """);

        log.Should().Equal(
            "42831ec2217774244b7221b784d0d49ce3aa212f2c02a4e035c17e2329aca12e21d514b25466931c7d8f6a5aac84aa051ba30b396a0aac973d58e091",
            "5bc94fbc3221a5db94fae95a",
            "true");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-wrapKey", "14.3.11")]
    public void Wrap_key_falls_back_to_encrypt_and_round_trips_a_jwk()
    {
        var log = Run("""
            var iv = new Uint8Array(12);
            Promise.all([
                crypto.subtle.generateKey({ name: 'AES-GCM', length: 128 }, false, ['wrapKey', 'unwrapKey']),
                crypto.subtle.importKey('jwk', { kty: 'oct', k: 'SmVmZQ', alg: 'HS256', ext: true, key_ops: ['sign', 'verify'] },
                    { name: 'HMAC', hash: 'SHA-256' }, true, ['sign']),
            ]).then(function (keys) {
                return crypto.subtle.wrapKey('jwk', keys[1], keys[0], { name: 'AES-GCM', iv: iv }).then(function (wrapped) {
                    log(wrapped.byteLength);
                    var hmac = { name: 'HMAC', hash: 'SHA-256' };
                    return crypto.subtle.unwrapKey('jwk', wrapped, keys[0], { name: 'AES-GCM', iv: iv }, hmac, true, ['verify'])
                        .then(function () { log('unexpected'); }, fail)
                        .then(function () {
                            return crypto.subtle.unwrapKey('jwk', wrapped, keys[0], { name: 'AES-GCM', iv: iv }, hmac, true, ['sign']);
                        });
                });
            }).then(function (key) {
                log(key.usages.join() + ',' + key.algorithm.length);
                return crypto.subtle.exportKey('jwk', key);
            }).then(function (jwk) { log(JSON.stringify(jwk)); }, fail);
            """);

        // The wrapped JSON is {"alg":"HS256","ext":true,"k":"SmVmZQ","key_ops":["sign"],"kty":"oct"} (70 bytes) plus a 16-byte tag.
        log.Should().Equal("86", "error:DataError:true", "sign,32", """{"alg":"HS256","ext":true,"k":"SmVmZQ","key_ops":["sign"],"kty":"oct"}""");
    }

    [TestMethod]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#cryptokey-interface-clone", "13.4")]
    public void Structured_clone_copies_a_usable_crypto_key()
    {
        var log = Run("""
            crypto.subtle.generateKey({ name: 'HMAC', hash: 'SHA-1' }, false, ['sign'])
                .then(function (key) {
                    var copy = structuredClone(key);
                    log(copy !== key && copy instanceof CryptoKey);
                    log(copy.type + ',' + copy.extractable + ',' + copy.usages.join() + ',' + copy.algorithm.length);
                    return Promise.all([
                        crypto.subtle.sign('HMAC', key, bytes('x')),
                        crypto.subtle.sign('HMAC', copy, bytes('x')),
                    ]);
                })
                .then(function (s) { log(hex(s[0]) === hex(s[1])); }, fail);
            """);

        log.Should().Equal("true", "secret,false,sign,512", "true");
    }

    private static string[] Run(string source)
    {
        using var page = new SessionPage();
        page.Run(Helpers + source);
        page.PumpUntilIdle();
        page.Errors.Should().BeEmpty();
        return page.Log;
    }
}
