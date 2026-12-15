using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using SmartBeam.Core.Measurement;
using SmartBeam.Link;
using SmartBeam.Protocol;
using Xunit;

namespace SmartBeam.Tests;

/// <summary>Reference implementation of the DEVICE side of protocol v1 (mirrors apps/ios LinkClient.swift).</summary>
internal sealed class TestDeviceClient : IAsyncDisposable
{
    private readonly ClientWebSocket _ws = new();
    private long _seq;
    public byte[]? Secret { get; set; }
    public byte[]? Key { get; private set; }
    public string DeviceId { get; }
    public string? LastError { get; private set; }

    public TestDeviceClient(string deviceId, string pinnedFingerprint)
    {
        DeviceId = deviceId;
        _ws.Options.RemoteCertificateValidationCallback = (_, cert, _, _) =>
            cert is not null && Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())).ToLowerInvariant() == pinnedFingerprint;
    }

    public async Task<bool> ConnectAsync(int port, string? pairingToken)
    {
        await _ws.ConnectAsync(new Uri($"wss://127.0.0.1:{port}{ProtocolInfo.WebSocketPath}"), CancellationToken.None);
        var clientNonce = LinkCrypto.RandomB64Url(16);
        await SendRaw(MsgType.Hello, new HelloBody(1, DeviceId, "iPhone16,1", "0.1.0", pairingToken, clientNonce, "Test iPhone"));
        var m = await Receive();
        if (m?.Type == MsgType.PairOk) { Secret = Convert.FromBase64String(m.BodyAs<PairOkBody>()!.DeviceSecret); m = await Receive(); }
        if (m?.Type == MsgType.Error) { LastError = m.BodyAs<ErrorBody>()!.Code; return false; }
        if (m?.Type != MsgType.Challenge || Secret is null) return false;
        var sn = m.BodyAs<ChallengeBody>()!.ServerNonce;
        await SendRaw(MsgType.Auth, new AuthBody(LinkCrypto.AuthProof(Secret, sn, clientNonce, DeviceId)));
        var ok = await Receive();
        if (ok?.Type == MsgType.Error) { LastError = ok.BodyAs<ErrorBody>()!.Code; return false; }
        Key = LinkCrypto.SessionKey(Secret, sn, clientNonce);
        return ok?.Type == MsgType.AuthOk && LinkCrypto.Verify(ok, Key);
    }

    public Task SendRaw<T>(string type, T body) => SendEnv(Envelope.Create(type, ++_seq, DeviceId, body));

    public Task Send<T>(string type, T body, long? seqOverride = null)
    {
        var e = Envelope.Create(type, seqOverride ?? ++_seq, DeviceId, body);
        LinkCrypto.Sign(e, Key!);
        return SendEnv(e);
    }

    public async Task SendFrame(FrameBody fb, byte[] payload)
    {
        var e = Envelope.Create(MsgType.Frame, ++_seq, DeviceId, fb);
        LinkCrypto.Sign(e, Key!);
        await _ws.SendAsync(BinaryFrame.Pack(e, payload), WebSocketMessageType.Binary, true, CancellationToken.None);
    }

    private Task SendEnv(Envelope e) => _ws.SendAsync(Encoding.UTF8.GetBytes(e.Serialize()), WebSocketMessageType.Text, true, CancellationToken.None);

    public async Task<Envelope?> Receive()
    {
        var buf = new byte[1 << 16];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var r = await _ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            return Envelope.Parse(Encoding.UTF8.GetString(buf, 0, r.Count));
        }
        catch (Exception) { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_ws.State == WebSocketState.Open) await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { }
        _ws.Dispose();
    }
}

public class LinkTests
{
    private static async Task<(DeviceLinkServer Server, InMemoryPairedDeviceStore Store)> StartServer()
    {
        var store = new InMemoryPairedDeviceStore();
        var server = new DeviceLinkServer(store, LinkCertificates.CreateSelfSigned());
        await server.StartAsync(0, IPAddress.Loopback);
        return (server, store);
    }

    private static PoseBody Pose => new(0.1, -0.2, 0, 0.01, 0.001, 0, -1, 0);

    [Fact]
    public void Envelope_SignVerify_DetectsTampering()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var e = Envelope.Create(MsgType.Telemetry, 5, "dev", new { a = 1 });
        LinkCrypto.Sign(e, key);
        var round = Envelope.Parse(e.Serialize());
        Assert.True(LinkCrypto.Verify(round, key));
        round.Body = "{\"a\":2}";
        Assert.False(LinkCrypto.Verify(round, key));
    }

    /// <summary>
    /// Cross-platform golden vectors. The SAME literals are asserted in
    /// apps/ios/SmartBeamKit/Tests/SmartBeamKitTests/ProtocolTests.swift and
    /// apps/android/app/src/test/java/com/autodcl/smartbeam/link/ProtocolTest.kt, so a mismatch fails one side.
    /// </summary>
    [Fact]
    public void GoldenVectors_MatchSwiftKitTests()
    {
        var secret = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        const string sn = "c2VydmVyTm9uY2UxMjM0", cn = "Y2xpZW50Tm9uY2U1Njc4";
        Assert.Equal("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=", Convert.ToBase64String(secret));
        Assert.Equal("pdb12Ya9Ii9YGZlMUVmhW4UiniqmmxK5rE27s/NRia4=", LinkCrypto.AuthProof(secret, sn, cn, "dev-1"));
        var key = LinkCrypto.SessionKey(secret, sn, cn);
        Assert.Equal("0c41ff2b714a471cab34885d2c7f043a1da4597a9679b8f3ae3e5c7810321221", Convert.ToHexString(key).ToLowerInvariant());
        var e = new Envelope { Type = MsgType.Ping, Seq = 7, Ts = 1765760000123, Dev = "dev-1", Body = "{\"echoTs\":1765760000123}" };
        Assert.Equal("1|ping|7|1765760000123|dev-1|{\"echoTs\":1765760000123}", LinkCrypto.Canonical(e));
        LinkCrypto.Sign(e, key);
        Assert.Equal("YocGztF/PBi7A3qzj7Cosm95eMsyuaJKwLRDqEMAkPE=", e.Mac);
    }

    [Fact]
    public void SequenceGuard_RejectsReplay()
    {
        var g = new SequenceGuard();
        Assert.True(g.Accept(1)); Assert.True(g.Accept(2)); Assert.False(g.Accept(2)); Assert.False(g.Accept(1)); Assert.True(g.Accept(10));
    }

    [Fact]
    public void PairingInvite_RoundTrips()
    {
        var inv = new PairingInvite("192.168.1.20", 47820, new string('a', 64), "tok_123", DateTimeOffset.FromUnixTimeSeconds(1800000000), "Bay 1 PC");
        var back = PairingInvite.Parse(inv.ToUri());
        Assert.Equal(inv, back);
    }

    [Fact]
    public async Task PairThenReconnect_TelemetryAndFramesFlow()
    {
        var (server, store) = await StartServer();
        await using var _ = server;
        var invite = server.CreateInvite("127.0.0.1", "Test PC");
        var gotFrame = new TaskCompletionSource<MeasurementFrame>();
        var gotTel = new TaskCompletionSource<TelemetryBody>();
        server.FrameArrived += (_, f) => gotFrame.TrySetResult(f);
        server.TelemetryArrived += (_, t) => gotTel.TrySetResult(t);

        byte[] secret;
        await using (var c = new TestDeviceClient("dev-1", invite.CertSha256Hex))
        {
            Assert.True(await c.ConnectAsync(server.Port, invite.Token));
            secret = c.Secret!;
        }
        Assert.NotNull(store.Get("dev-1"));

        // Token is single use.
        await using (var c2 = new TestDeviceClient("dev-2", invite.CertSha256Hex))
        {
            Assert.False(await c2.ConnectAsync(server.Port, invite.Token));
            Assert.Equal("PAIRING_TOKEN", c2.LastError);
        }

        // Reconnect with stored secret (no token).
        await using var dev = new TestDeviceClient("dev-1", invite.CertSha256Hex) { Secret = secret };
        Assert.True(await dev.ConnectAsync(server.Port, null));
        await dev.Send(MsgType.Telemetry, new TelemetryBody(Pose, "normal", 2950, 0.93, 0.8, "nominal", 0.008, 100, 0.9, true, true, true));
        var tel = await gotTel.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2950, tel.LidarScreenDistanceMm);

        int w = 64, h = 48;
        var payload = new byte[w * h * 2];
        for (int i = 0; i < w * h; i++) { ushort v = (ushort)(i * 10); payload[2 * i] = (byte)v; payload[2 * i + 1] = (byte)(v >> 8); }
        var fb = new FrameBody("measurement", "gray16le_linear", w, h, 0.008, 100, true, 1.0, true, true, true, Pose,
            [50, 50, 31.5, 23.5], null, 2950, 123456789, LinkCrypto.Sha256Hex(payload), CommandId: "cmd-42");
        await dev.SendFrame(fb, payload);
        var frame = await gotFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("cmd-42", frame.CommandId); // capture answers are matched to their command, never to a streamed frame
        Assert.Equal(DataOrigin.Device, frame.Origin);
        Assert.Equal("dev-1", frame.DeviceId);
        Assert.True(frame.Image.IsLinear);
        Assert.Equal(10 / 65535f, frame.Image[1, 0], 6);
        Assert.Equal(50, frame.Intrinsics!.Fx);
    }

    [Fact]
    public async Task UnpairedDevice_IsRefused()
    {
        var (server, _) = await StartServer();
        await using var __ = server;
        await using var c = new TestDeviceClient("stranger", server.CertificateFingerprint) { Secret = RandomNumberGenerator.GetBytes(32) };
        Assert.False(await c.ConnectAsync(server.Port, null));
        Assert.Equal("NOT_PAIRED", c.LastError);
    }

    [Fact]
    public async Task WrongSecret_FailsAuthentication()
    {
        var (server, store) = await StartServer();
        await using var __ = server;
        store.Save(new PairedDevice("dev-x", "m", "n", RandomNumberGenerator.GetBytes(32), DateTimeOffset.UtcNow));
        await using var c = new TestDeviceClient("dev-x", server.CertificateFingerprint) { Secret = RandomNumberGenerator.GetBytes(32) };
        Assert.False(await c.ConnectAsync(server.Port, null));
        Assert.Equal("AUTH", c.LastError);
    }

    [Fact]
    public async Task WrongCertificatePin_RefusesConnection()
    {
        var (server, _) = await StartServer();
        await using var __ = server;
        await using var c = new TestDeviceClient("dev", new string('0', 64));
        await Assert.ThrowsAnyAsync<Exception>(() => c.ConnectAsync(server.Port, "x"));
    }
}
