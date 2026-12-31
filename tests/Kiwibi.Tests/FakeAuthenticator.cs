using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kiwibi.Tests;

/// <summary>
/// Un authentificateur de téléphone, pour les essais : il crée une clé (ECDSA P-256) et signe les réponses WebAuthn
/// comme le ferait Face ID, avec l'attestation « none ». Les réponses ont la forme de <c>PublicKeyCredential.toJSON()</c>.
/// </summary>
public sealed class FakeAuthenticator(string origin = "http://localhost") : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _id = RandomNumberGenerator.GetBytes(32);
    private byte[] _userHandle = [];
    private uint _count;

    public string Id => B64(_id);

    /// <summary>La réponse à <c>navigator.credentials.create</c>, d'après les options reçues du serveur.</summary>
    public JsonElement Create(JsonElement options, bool verified = true)
    {
        var rpId = options.GetProperty("rp").GetProperty("id").GetString()!;
        _userHandle = Base64Url.DecodeFromChars(options.GetProperty("user").GetProperty("id").GetString()!);
        var clientData = ClientData("webauthn.create", options.GetProperty("challenge").GetString()!);
        var p = _key.ExportParameters(false);
        var cose = Cbor.Map(
            (Cbor.Int(1), Cbor.Int(2)), (Cbor.Int(3), Cbor.Int(-7)), (Cbor.Int(-1), Cbor.Int(1)),
            (Cbor.Int(-2), Cbor.Bytes(p.Q.X!)), (Cbor.Int(-3), Cbor.Bytes(p.Q.Y!)));
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)_id.Length);
        var authData = Concat(Header(rpId, verified, attested: true), new byte[16], length, _id, cose);
        var attestation = Cbor.Map((Cbor.Text("fmt"), Cbor.Text("none")), (Cbor.Text("attStmt"), Cbor.Map()), (Cbor.Text("authData"), Cbor.Bytes(authData)));
        return Credential(new JsonObject
        {
            ["clientDataJSON"] = B64(clientData),
            ["attestationObject"] = B64(attestation),
            ["transports"] = new JsonArray("internal"),
        });
    }

    /// <summary>La réponse à <c>navigator.credentials.get</c>.</summary>
    public JsonElement Sign(JsonElement options, bool verified = true)
    {
        var rpId = options.GetProperty("rpId").GetString()!;
        var clientData = ClientData("webauthn.get", options.GetProperty("challenge").GetString()!);
        var authData = Header(rpId, verified, attested: false);
        var signature = _key.SignData(Concat(authData, SHA256.HashData(clientData)), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return Credential(new JsonObject
        {
            ["clientDataJSON"] = B64(clientData),
            ["authenticatorData"] = B64(authData),
            ["signature"] = B64(signature),
            ["userHandle"] = B64(_userHandle),
        });
    }

    private JsonElement Credential(JsonObject response) => JsonSerializer.SerializeToElement(new JsonObject
    {
        ["id"] = Id, ["rawId"] = Id, ["type"] = "public-key", ["authenticatorAttachment"] = "platform",
        ["response"] = response, ["clientExtensionResults"] = new JsonObject(),
    });

    private byte[] ClientData(string type, string challenge) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { type, challenge, origin, crossOrigin = false }));

    /// <summary>Empreinte du site, drapeaux (présence, vérification de la personne, clé jointe), compteur.</summary>
    private byte[] Header(string rpId, bool verified, bool attested)
    {
        var flags = (byte)(0x01 | (verified ? 0x04 : 0) | (attested ? 0x40 : 0));
        var count = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(count, ++_count);
        return Concat(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), [flags], count);
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(p => p)];
    private static string B64(byte[] bytes) => Base64Url.EncodeToString(bytes);

    public void Dispose() => _key.Dispose();

    /// <summary>Juste ce qu'il faut de CBOR (RFC 8949) pour une attestation : entiers, octets, textes, tables.</summary>
    private static class Cbor
    {
        public static byte[] Int(long value) => value >= 0 ? Head(0, (ulong)value) : Head(1, (ulong)(-1 - value));
        public static byte[] Bytes(byte[] value) => [.. Head(2, (ulong)value.Length), .. value];
        public static byte[] Text(string value) { var b = Encoding.UTF8.GetBytes(value); return [.. Head(3, (ulong)b.Length), .. b]; }
        public static byte[] Map(params (byte[] Key, byte[] Value)[] entries) =>
            [.. Head(5, (ulong)entries.Length), .. entries.SelectMany(e => e.Key.Concat(e.Value))];

        private static byte[] Head(int major, ulong value) => value switch
        {
            < 24 => [(byte)(major << 5 | (int)value)],
            <= byte.MaxValue => [(byte)(major << 5 | 24), (byte)value],
            _ => [(byte)(major << 5 | 25), (byte)(value >> 8), (byte)value],
        };
    }
}
