using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SmartBeam.Protocol;

/// <summary>
/// Cryptographic helpers. Design (see SECURITY.md):
/// • TLS (desktop self-signed ECDSA P-256 certificate) pinned by SHA-256 fingerprint delivered in the pairing QR code.
/// • One-time pairing token (128-bit, ≤ 5 min) → desktop issues a 256-bit device secret over the pinned channel.
/// • Every connection: challenge–response proof of the device secret, then HKDF-derived session key.
/// • Every post-handshake message: HMAC-SHA256 over a canonical string, strictly increasing sequence numbers.
/// </summary>
public static class LinkCrypto
{
    public static string RandomB64Url(int bytes) => B64Url(RandomNumberGenerator.GetBytes(bytes));

    public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    public static string AuthProof(byte[] deviceSecret, string serverNonce, string clientNonce, string deviceId) =>
        Convert.ToBase64String(HMACSHA256.HashData(deviceSecret, Encoding.UTF8.GetBytes($"auth|v{ProtocolInfo.Version}|{serverNonce}|{clientNonce}|{deviceId}")));

    public static bool VerifyProof(byte[] deviceSecret, string serverNonce, string clientNonce, string deviceId, string proof)
    {
        var expected = Convert.FromBase64String(AuthProof(deviceSecret, serverNonce, clientNonce, deviceId));
        byte[] got;
        try { got = Convert.FromBase64String(proof); } catch (FormatException) { return false; }
        return CryptographicOperations.FixedTimeEquals(expected, got);
    }

    public static byte[] SessionKey(byte[] deviceSecret, string serverNonce, string clientNonce) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, deviceSecret, 32,
            Encoding.UTF8.GetBytes(serverNonce + "|" + clientNonce), Encoding.UTF8.GetBytes("smartbeam session v1"));

    public static string Canonical(Envelope e) =>
        $"{e.V}|{e.Type}|{e.Seq}|{e.Ts}|{e.Dev}|{e.Body}";

    public static void Sign(Envelope e, byte[] key) =>
        e.Mac = Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(Canonical(e))));

    public static bool Verify(Envelope e, byte[] key)
    {
        if (e.Mac is null) return false;
        byte[] got;
        try { got = Convert.FromBase64String(e.Mac); } catch (FormatException) { return false; }
        var exp = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(Canonical(e)));
        return CryptographicOperations.FixedTimeEquals(exp, got);
    }

    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}

/// <summary>Rejects replayed or reordered messages: sequence numbers must strictly increase per direction and session.</summary>
public sealed class SequenceGuard
{
    private long _last = -1;
    public bool Accept(long seq)
    {
        if (seq <= _last) return false;
        _last = seq;
        return true;
    }
}

/// <summary>Binary frame layout: [uint32 BE header length][UTF-8 envelope JSON][payload]. Header body carries PayloadSha256.</summary>
public static class BinaryFrame
{
    public static byte[] Pack(Envelope header, ReadOnlySpan<byte> payload)
    {
        var h = Encoding.UTF8.GetBytes(header.Serialize());
        var buf = new byte[4 + h.Length + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)h.Length);
        h.CopyTo(buf, 4);
        payload.CopyTo(buf.AsSpan(4 + h.Length));
        return buf;
    }

    public static (Envelope Header, ReadOnlyMemory<byte> Payload) Unpack(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 4) throw new FormatException("Binary frame too short.");
        uint len = BinaryPrimitives.ReadUInt32BigEndian(data.Span);
        if (len > 64 * 1024 || 4 + len > data.Length) throw new FormatException("Invalid binary header length.");
        var env = Envelope.Parse(Encoding.UTF8.GetString(data.Span.Slice(4, (int)len)));
        return (env, data[(4 + (int)len)..]);
    }
}

/// <summary>Contents of the pairing QR code.</summary>
public sealed record PairingInvite(string Host, int Port, string CertSha256Hex, string Token, DateTimeOffset Expires, string DesktopName)
{
    public string ToUri() =>
        $"{ProtocolInfo.QrScheme}://pair?v={ProtocolInfo.Version}&h={Uri.EscapeDataString(Host)}&p={Port}&fp={CertSha256Hex}&t={Token}&e={Expires.ToUnixTimeSeconds()}&n={Uri.EscapeDataString(DesktopName)}";

    public static PairingInvite Parse(string uri)
    {
        var u = new Uri(uri);
        if (u.Scheme != ProtocolInfo.QrScheme || u.Host != "pair") throw new FormatException("Not a SmartBeam pairing code.");
        var q = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(kv => kv.Split('=', 2)).ToDictionary(a => a[0], a => Uri.UnescapeDataString(a.Length > 1 ? a[1] : ""));
        if (int.Parse(q["v"]) != ProtocolInfo.Version) throw new FormatException("Unsupported protocol version.");
        return new PairingInvite(q["h"], int.Parse(q["p"]), q["fp"], q["t"], DateTimeOffset.FromUnixTimeSeconds(long.Parse(q["e"])), q.GetValueOrDefault("n", ""));
    }
}
