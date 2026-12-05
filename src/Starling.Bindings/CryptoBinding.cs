// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Js.Hosting;
using Starling.Js.Runtime;
using Starling.Net.Crypto;
using static Starling.Bindings.WebCryptoConversions;

namespace Starling.Bindings;

public static class CryptoBinding
{
    /// <summary>Install <c>Crypto</c>, <c>SubtleCrypto</c>, <c>CryptoKey</c> and
    /// the global <c>crypto</c>. A second call is a no-op.</summary>
    public static void Install(JsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var realm = runtime.Realm;
        if (realm.GlobalObject.HasOwn("crypto"))
        {
            return;
        }

        WebCryptoBindings.Install(realm);
        if (IdlInterfaces.IsSecureContext(realm))
        {
            WebCryptoBindings.InstallSubtleOperations(realm);
        }

        realm.GlobalObject.DefineOwnProperty("crypto",
            PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, new WindowCrypto()), writable: true, enumerable: true, configurable: true));
    }
}

internal static partial class WebCryptoBindings
{
    private static readonly ConditionalWeakTable<JsObject, JsObject> CachedAlgorithms = [];
    private static readonly ConditionalWeakTable<JsObject, JsObject> CachedUsages = [];

    /// <summary>The twelve SubtleCrypto methods. Web IDL turns every exception of
    /// a promise-returning operation, including argument conversion and the
    /// receiver check, into a rejection.</summary>
    internal static void InstallSubtleOperations(JsRealm realm)
    {
        var prototype = IdlInterfaces.ExistingPrototype(realm, "SubtleCrypto");
        Define(realm, prototype, "encrypt", 3, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var key = Key(realm, args[1]);
            var data = IdlMarshal.ToBufferSource(realm, args[2]);
            var parameters = Cipher(realm, CryptoOperation.Encrypt, algorithm);
            return NewArrayBuffer(realm, subtle.Encrypt(parameters, key, data.ReadBytes.ToArray()));
        });
        Define(realm, prototype, "decrypt", 3, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var key = Key(realm, args[1]);
            var data = IdlMarshal.ToBufferSource(realm, args[2]);
            var parameters = Cipher(realm, CryptoOperation.Decrypt, algorithm);
            return NewArrayBuffer(realm, subtle.Decrypt(parameters, key, data.ReadBytes.ToArray()));
        });
        Define(realm, prototype, "sign", 3, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var key = Key(realm, args[1]);
            var data = IdlMarshal.ToBufferSource(realm, args[2]);
            var parameters = Signature(realm, CryptoOperation.Sign, algorithm);
            return NewArrayBuffer(realm, subtle.Sign(parameters, key, data.ReadBytes.ToArray()));
        });
        Define(realm, prototype, "verify", 4, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var key = Key(realm, args[1]);
            var signature = IdlMarshal.ToBufferSource(realm, args[2]);
            var data = IdlMarshal.ToBufferSource(realm, args[3]);
            var parameters = Signature(realm, CryptoOperation.Verify, algorithm);
            var signatureBytes = signature.ReadBytes.ToArray();
            return JsValue.Boolean(subtle.Verify(parameters, key, signatureBytes, data.ReadBytes.ToArray()));
        });
        Define(realm, prototype, "digest", 2, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var data = IdlMarshal.ToBufferSource(realm, args[1]);
            var digest = Digest(realm, algorithm);
            return NewArrayBuffer(realm, subtle.Digest(digest, data.ReadBytes.ToArray()));
        });
        Define(realm, prototype, "generateKey", 3, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var extractable = JsValue.ToBoolean(args[1]);
            var usages = Usages(realm, args[2]);
            var parameters = KeyGen(realm, algorithm);
            return subtle.GenerateKey(parameters, extractable, usages) switch
            {
                GeneratedKey.Secret secret => IdlInterfaces.Wrap(realm, secret.Key),
                GeneratedKey.Pair pair => KeyPair(realm, pair),
                _ => throw new InvalidOperationException(),
            };
        });
        Define(realm, prototype, "deriveKey", 5, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var baseKey = Key(realm, args[1]);
            var derivedKeyType = AlgorithmIdentifier(realm, args[2]);
            var extractable = JsValue.ToBoolean(args[3]);
            var usages = Usages(realm, args[4]);
            var parameters = Derive(realm, algorithm);
            var import = Import(realm, derivedKeyType);
            var length = KeyLength(realm, derivedKeyType);
            return IdlInterfaces.Wrap(realm, subtle.DeriveKey(parameters, baseKey, import, length, extractable, usages));
        });
        Define(realm, prototype, "deriveBits", 2, (subtle, args) =>
        {
            var algorithm = AlgorithmIdentifier(realm, args[0]);
            var baseKey = Key(realm, args[1]);
            var lengthArgument = IdlMarshal.Argument(args, 2);
            uint? length = lengthArgument.IsNullish ? null : AbstractOperations.ToUint32(realm, lengthArgument);
            var parameters = Derive(realm, algorithm);
            return NewArrayBuffer(realm, subtle.DeriveBits(parameters, baseKey, length));
        });
        Define(realm, prototype, "importKey", 5, (subtle, args) =>
        {
            var format = Format(realm, args[0]);
            var (buffer, jwk) = KeyDataUnion(realm, args[1]);
            var algorithm = AlgorithmIdentifier(realm, args[2]);
            var extractable = JsValue.ToBoolean(args[3]);
            var usages = Usages(realm, args[4]);
            var parameters = Import(realm, algorithm);
            KeyData keyData = (format, buffer, jwk) switch
            {
                (KeyFormat.Jwk, _, { } dictionary) => new KeyData.Jwk(dictionary),
                (not KeyFormat.Jwk, { } bytes, _) => new KeyData.Bytes(bytes.ReadBytes.ToArray()),
                _ => throw new JsThrow(realm.NewTypeError(format == KeyFormat.Jwk
                    ? "The jwk format needs a JsonWebKey."
                    : "This format needs a BufferSource.")),
            };
            return IdlInterfaces.Wrap(realm, subtle.ImportKey(format, keyData, parameters, extractable, usages));
        });
        Define(realm, prototype, "exportKey", 2, (subtle, args) =>
        {
            var format = Format(realm, args[0]);
            var key = Key(realm, args[1]);
            return subtle.ExportKey(format, key) switch
            {
                ExportedKey.Bytes bytes => NewArrayBuffer(realm, bytes.Data),
                ExportedKey.Jwk exported => FromJsonWebKey(realm, exported.Key),
                _ => throw new InvalidOperationException(),
            };
        });
        Define(realm, prototype, "wrapKey", 4, (subtle, args) =>
        {
            var format = Format(realm, args[0]);
            var key = Key(realm, args[1]);
            var wrappingKey = Key(realm, args[2]);
            var algorithm = AlgorithmIdentifier(realm, args[3]);
            var parameters = WrapParams(realm, CryptoOperation.WrapKey, CryptoOperation.Encrypt, algorithm);
            return NewArrayBuffer(realm, subtle.WrapKey(format, key, wrappingKey, parameters));
        });
        Define(realm, prototype, "unwrapKey", 7, (subtle, args) =>
        {
            var format = Format(realm, args[0]);
            var wrappedKey = IdlMarshal.ToBufferSource(realm, args[1]);
            var unwrappingKey = Key(realm, args[2]);
            var algorithm = AlgorithmIdentifier(realm, args[3]);
            var unwrappedKeyAlgorithm = AlgorithmIdentifier(realm, args[4]);
            var extractable = JsValue.ToBoolean(args[5]);
            var usages = Usages(realm, args[6]);
            var parameters = WrapParams(realm, CryptoOperation.UnwrapKey, CryptoOperation.Decrypt, algorithm);
            var import = Import(realm, unwrappedKeyAlgorithm);
            var key = subtle.UnwrapKey(format, wrappedKey.ReadBytes.ToArray(), unwrappingKey, parameters, import, extractable, usages);
            return IdlInterfaces.Wrap(realm, key);
        });
    }

    private static partial JsValue CryptoGetRandomValues(JsRealm realm, WindowCrypto self, JsValue[] args)
    {
        if (!args[0].IsObject || args[0].AsObject is not (JsTypedArray or JsDataView)
            || args[0].AsObject is JsTypedArray { Buffer.IsShared: true } or JsDataView { Buffer.IsShared: true })
        {
            throw new JsThrow(realm.NewTypeError("getRandomValues requires an ArrayBufferView."));
        }

        if (args[0].AsObject is not JsTypedArray
            {
                Kind: JsTypedArrayKind.Int8 or JsTypedArrayKind.Uint8 or JsTypedArrayKind.Uint8Clamped or JsTypedArrayKind.Int16
                    or JsTypedArrayKind.Uint16 or JsTypedArrayKind.Int32 or JsTypedArrayKind.Uint32 or JsTypedArrayKind.BigInt64
                    or JsTypedArrayKind.BigUint64,
            } array)
        {
            throw DomExceptionBinding.Throw(realm, "TypeMismatchError", "getRandomValues requires an integer typed array.");
        }

        if (!WindowCrypto.TryFillRandomValues(array.Buffer.GetSpan(array.ByteOffset, array.ByteLength)))
        {
            throw DomExceptionBinding.Throw(realm, "QuotaExceededError",
                $"getRandomValues: byte length {array.ByteLength} exceeds the {WindowCrypto.MaximumRandomBytes}-byte quota.");
        }

        return args[0];
    }

    private static partial JsValue CryptoKeyAlgorithm(JsRealm realm, WebCryptoKey self, JsObject wrapper) =>
        JsValue.Object(CachedAlgorithms.GetValue(wrapper, _ => FromKeyAlgorithm(realm, self.Algorithm)));

    private static partial JsValue CryptoKeyUsages(JsRealm realm, WebCryptoKey self, JsObject wrapper) =>
        JsValue.Object(CachedUsages.GetValue(wrapper, _ => new JsArray(realm, CryptoAlgorithms.UsageList(self.Usages).Select(JsValue.String).ToArray())));

    private static void Define(JsRealm realm, JsObject prototype, string name, int length, Func<SubtleCrypto, JsValue[], JsValue> body) =>
        IdlInterfaces.PromiseOperation(realm, prototype, name, length, (thisValue, args) =>
        {
            var subtle = IdlMarshal.Receiver<SubtleCrypto>(realm, thisValue, "SubtleCrypto", name);
            IdlMarshal.RequireArguments(realm, args, length, "SubtleCrypto", name);
            try
            {
                return body(subtle, args);
            }
            catch (WebCryptoException ex)
            {
                throw ex.DomExceptionName is { } domName
                    ? DomExceptionBinding.Throw(realm, domName, ex.Message)
                    : new JsThrow(realm.NewTypeError(ex.Message));
            }
        });

    private static WebCryptoKey Key(JsRealm realm, JsValue value) => IdlMarshal.ToInterface<WebCryptoKey>(realm, value, "CryptoKey");

    /// <summary>wrapKey and unwrapKey normalize for their own operation first,
    /// then fall back to encrypt or decrypt.</summary>
    private static CipherParams WrapParams(JsRealm realm, CryptoOperation operation, CryptoOperation fallback, JsValue algorithm)
    {
        try
        {
            return Cipher(realm, operation, algorithm);
        }
        catch (JsThrow)
        {
            return Cipher(realm, fallback, algorithm);
        }
    }

    private static JsValue KeyPair(JsRealm realm, GeneratedKey.Pair pair)
    {
        var result = realm.NewOrdinaryObject();
        result.DefineOwnProperty("privateKey", PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, pair.PrivateKey), true, true, true));
        result.DefineOwnProperty("publicKey", PropertyDescriptor.Data(IdlInterfaces.Wrap(realm, pair.PublicKey), true, true, true));
        return JsValue.Object(result);
    }
}
