using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Logging;
using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;
using SmartBeam.Protocol;

namespace SmartBeam.Link;

public sealed record PairedDevice(string DeviceId, string Model, string Name, byte[] Secret, DateTimeOffset PairedAt);

/// <summary>Persistence of paired-device secrets. The desktop implementation encrypts secrets at rest (DPAPI).</summary>
public interface IPairedDeviceStore
{
    PairedDevice? Get(string deviceId);
    void Save(PairedDevice device);
    void Revoke(string deviceId);
    IReadOnlyList<PairedDevice> All();
}

public sealed class InMemoryPairedDeviceStore : IPairedDeviceStore
{
    private readonly ConcurrentDictionary<string, PairedDevice> _d = new();
    public PairedDevice? Get(string id) => _d.TryGetValue(id, out var d) ? d : null;
    public void Save(PairedDevice device) => _d[device.DeviceId] = device;
    public void Revoke(string id) => _d.TryRemove(id, out _);
    public IReadOnlyList<PairedDevice> All() => _d.Values.ToList();
}

public sealed record LinkStatus(string DeviceId, string Model, bool Connected, double RoundTripMs, long FramesReceived, long MessagesRejected);

/// <summary>
/// Local-network device link (WSS). Accepts one authenticated measurement device at a time.
/// Exposes measurement frames through <see cref="IFrameSource"/> so the same pipeline serves simulator and device.
/// </summary>
public sealed class DeviceLinkServer : IFrameSource, IAsyncDisposable
{
    private readonly IPairedDeviceStore _store;
    private readonly X509Certificate2 _cert;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new();
    private WebApplication? _app;
    private Session? _active;

    public int Port { get; private set; }
    public string CertificateFingerprint => LinkCertificates.Fingerprint(_cert);
    public DataOrigin Origin => DataOrigin.Device;
    public string DeviceId => _active?.DeviceId ?? "none";
    public bool IsConnected => _active is not null;
    public TelemetryBody? LastTelemetry { get; private set; }
    public CapabilitiesBody? Capabilities { get; private set; }
    public LinkStatus? Status => _active is null ? null : new(_active.DeviceId, _active.Model, true, _active.RttMs, _active.Frames, _active.Rejected);

    public event EventHandler<MeasurementFrame>? FrameArrived;
    public event EventHandler<(byte[] Jpeg, FrameBody Header)>? PreviewArrived;
    public event EventHandler<TelemetryBody>? TelemetryArrived;
    public event EventHandler<string>? DeviceConnected;
    public event EventHandler<string>? DeviceDisconnected;
    public event EventHandler<string>? Log;

    public DeviceLinkServer(IPairedDeviceStore store, X509Certificate2 cert)
    {
        _store = store;
        _cert = cert;
    }

    public async Task StartAsync(int port = ProtocolInfo.DefaultPort, IPAddress? bind = null, CancellationToken ct = default)
    {
        if (port == 0)
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
        }
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = 64 * 1024 * 1024;
            k.Listen(bind ?? IPAddress.Any, port, o => o.UseHttps(new HttpsConnectionAdapterOptions
            {
                ServerCertificate = _cert,
                SslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
            }));
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        app.Map(ProtocolInfo.WebSocketPath, async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await HandleAsync(ws, ctx.RequestAborted);
        });
        app.MapGet("/", () => Results.Text("AutoDCL SmartBeam Pro device link. WebSocket endpoint: " + ProtocolInfo.WebSocketPath));
        await app.StartAsync(ct);
        _app = app;
        Port = port;
        Log?.Invoke(this, $"Device link listening on port {Port} (TLS, fingerprint {CertificateFingerprint[..16]}…)");
    }

    /// <summary>Issues a single-use pairing invitation valid for <paramref name="validity"/> (default 5 minutes).</summary>
    public PairingInvite CreateInvite(string host, string desktopName, TimeSpan? validity = null)
    {
        var token = LinkCrypto.RandomB64Url(16);
        var exp = DateTimeOffset.UtcNow + (validity ?? TimeSpan.FromMinutes(5));
        foreach (var kv in _tokens.Where(kv => kv.Value < DateTimeOffset.UtcNow).ToList()) _tokens.TryRemove(kv.Key, out _);
        _tokens[token] = exp;
        return new PairingInvite(host, Port, CertificateFingerprint, token, exp, desktopName);
    }

    /// <summary>Sends a command to the connected device. Returns the commandId used, or null when no device is connected.</summary>
    public async Task<string?> SendCommandAsync(string name, System.Text.Json.Nodes.JsonObject? args = null, string? commandId = null)
    {
        var s = _active;
        if (s is null) return null;
        commandId ??= Guid.NewGuid().ToString("N");
        await s.SendAsync(MsgType.Command, new CommandBody(name, args, commandId));
        return commandId;
    }

    private async Task HandleAsync(WebSocket ws, CancellationToken ct)
    {
        var s = new Session(ws);
        try
        {
            // ---- Handshake -------------------------------------------------------------------------
            var first = await s.ReceiveAsync(ct);
            if (first is null || first.Value.Env.Type != MsgType.Hello) { await s.FailAsync("PROTOCOL", "Expected hello."); return; }
            var hello = first.Value.Env.BodyAs<HelloBody>();
            if (hello is null || hello.Protocol != ProtocolInfo.Version) { await s.FailAsync("VERSION", $"Protocol {ProtocolInfo.Version} required."); return; }
            if (string.IsNullOrWhiteSpace(hello.DeviceId) || hello.DeviceId.Length > 128) { await s.FailAsync("PROTOCOL", "Invalid device id."); return; }
            s.DeviceId = hello.DeviceId;
            s.Model = hello.DeviceModel;

            var device = _store.Get(hello.DeviceId);
            if (hello.PairingToken is not null)
            {
                if (!_tokens.TryRemove(hello.PairingToken, out var exp) || exp < DateTimeOffset.UtcNow)
                { await s.FailAsync("PAIRING_TOKEN", "Pairing code invalid or expired. Generate a new QR code."); return; }
                device = new PairedDevice(hello.DeviceId, hello.DeviceModel, hello.DeviceName ?? hello.DeviceModel, RandomNumberGenerator.GetBytes(32), DateTimeOffset.UtcNow);
                _store.Save(device);
                await s.SendRawAsync(MsgType.PairOk, new PairOkBody(Convert.ToBase64String(device.Secret)));
                Log?.Invoke(this, $"Paired new device {device.Name} ({device.DeviceId}).");
            }
            if (device is null) { await s.FailAsync("NOT_PAIRED", "Device is not paired with this workstation. Scan the pairing QR code."); return; }

            var serverNonce = LinkCrypto.RandomB64Url(16);
            await s.SendRawAsync(MsgType.Challenge, new ChallengeBody(serverNonce));
            var auth = await s.ReceiveAsync(ct);
            var ab = auth?.Env.Type == MsgType.Auth ? auth.Value.Env.BodyAs<AuthBody>() : null;
            if (ab is null || !LinkCrypto.VerifyProof(device.Secret, serverNonce, hello.ClientNonce, hello.DeviceId, ab.Proof))
            { await s.FailAsync("AUTH", "Authentication failed."); return; }
            s.Key = LinkCrypto.SessionKey(device.Secret, serverNonce, hello.ClientNonce);
            await s.SendAsync(MsgType.AuthOk, new AuthOkBody(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));

            var previous = Interlocked.Exchange(ref _active, s);
            if (previous is not null) await previous.CloseAsync("Replaced by a newer connection.");
            DeviceConnected?.Invoke(this, s.DeviceId);
            // Protocol-level ping every 2 s for the connection-quality (RTT) readout.
            using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _ = Task.Run(async () =>
            {
                while (!pingCts.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    try { await s.SendAsync(MsgType.Ping, new { }); await Task.Delay(2000, pingCts.Token); }
                    catch (Exception) { break; }
                }
            });

            // ---- Authenticated message loop ---------------------------------------------------------
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var m = await s.ReceiveAsync(ct);
                if (m is null) break;
                var (env, payload) = m.Value;
                if (!LinkCrypto.Verify(env, s.Key!) || !s.InSeq.Accept(env.Seq) || env.Dev != s.DeviceId)
                {
                    s.Rejected++;
                    Log?.Invoke(this, $"Rejected message type={env.Type} seq={env.Seq} (MAC/sequence/device check failed).");
                    continue;
                }
                switch (env.Type)
                {
                    case MsgType.Telemetry:
                        LastTelemetry = env.BodyAs<TelemetryBody>();
                        if (LastTelemetry is not null) TelemetryArrived?.Invoke(this, LastTelemetry);
                        break;
                    case MsgType.Capabilities:
                        Capabilities = env.BodyAs<CapabilitiesBody>();
                        break;
                    case MsgType.Ping:
                        await s.SendAsync(MsgType.Pong, new { echoTs = env.Ts });
                        break;
                    case MsgType.Pong:
                        // RTT from the echoed desktop timestamp (same clock) — never from the device's ts (clock skew).
                        if (env.BodyAs<System.Text.Json.Nodes.JsonObject>()?["echoTs"]?.GetValue<long>() is long echo)
                            s.RttMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - echo;
                        break;
                    case MsgType.Ack:
                        Log?.Invoke(this, $"Device ack: {env.Body}");
                        break;
                    case MsgType.Frame when payload is not null:
                        HandleFrame(s, env, payload.Value);
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex) { Log?.Invoke(this, "Link error: " + ex.Message); }
        catch (FormatException ex) { Log?.Invoke(this, "Malformed message: " + ex.Message); }
        finally
        {
            if (Interlocked.CompareExchange(ref _active, null, s) == s)
                DeviceDisconnected?.Invoke(this, s.DeviceId);
        }
    }

    private void HandleFrame(Session s, Envelope env, ReadOnlyMemory<byte> payload)
    {
        var fb = env.BodyAs<FrameBody>();
        if (fb is null) return;
        if (LinkCrypto.Sha256Hex(payload.Span) != fb.PayloadSha256) { s.Rejected++; Log?.Invoke(this, "Frame payload hash mismatch."); return; }
        s.Frames++;
        if (fb.Stream == "preview" || fb.Format == "jpeg")
        {
            PreviewArrived?.Invoke(this, (payload.ToArray(), fb));
            return;
        }
        var img = Decode(fb, payload.Span);
        if (img is null) { Log?.Invoke(this, $"Unsupported frame format {fb.Format}."); return; }
        CameraIntrinsics? intr = fb.Intrinsics is { Length: 4 } k
            ? new CameraIntrinsics(fb.Width, fb.Height, k[0], k[1], k[2], k[3],
                fb.Distortion is { Length: >= 4 } d ? d[0] : 0, fb.Distortion is { Length: >= 4 } d2 ? d2[1] : 0,
                fb.Distortion is { Length: >= 5 } d3 ? d3[4] : 0, fb.Distortion is { Length: >= 4 } d4 ? d4[2] : 0, fb.Distortion is { Length: >= 4 } d5 ? d5[3] : 0)
            : null;
        FrameArrived?.Invoke(this, new MeasurementFrame
        {
            Image = img,
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(env.Ts),
            Sequence = env.Seq,
            Exposure = new ExposureInfo(fb.ExposureDurationS, fb.Iso, fb.Linear, (float)fb.ClipLevel, fb.ExposureLocked, fb.WhiteBalanceLocked, fb.FocusLocked),
            Pose = new DevicePose(fb.Pose.PitchDeg, fb.Pose.RollDeg, fb.Pose.RotationRateDegPerS, fb.Pose.UserAccelG),
            Origin = DataOrigin.Device,
            DeviceId = s.DeviceId,
            LidarScreenDistanceMm = fb.LidarScreenDistanceMm,
            Intrinsics = intr,
            CommandId = fb.CommandId,
        });
    }

    public static GrayImage? Decode(FrameBody fb, ReadOnlySpan<byte> p)
    {
        int n = fb.Width * fb.Height;
        if (fb.Width <= 0 || fb.Height <= 0 || fb.Width > 8192 || fb.Height > 8192) return null;
        switch (fb.Format)
        {
            case "gray16le_linear" when p.Length == 2 * n:
            {
                var img = new GrayImage(fb.Width, fb.Height) { IsLinear = true };
                for (int i = 0; i < n; i++) img.Data[i] = (p[2 * i] | (p[2 * i + 1] << 8)) / 65535f;
                return img;
            }
            case "gray8_srgb" when p.Length == n:
            {
                var img = new GrayImage(fb.Width, fb.Height) { IsLinear = false };
                for (int i = 0; i < n; i++) img.Data[i] = p[i] / 255f;
                return img;
            }
            default: return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_active is not null) await _active.CloseAsync("Server stopping.");
        if (_app is not null) await _app.DisposeAsync();
    }

    private sealed class Session(WebSocket ws)
    {
        private readonly SemaphoreSlim _send = new(1, 1);
        private long _outSeq;
        public string DeviceId { get; set; } = "";
        public string Model { get; set; } = "";
        public byte[]? Key { get; set; }
        public SequenceGuard InSeq { get; } = new();
        public double RttMs { get; set; }
        public long Frames { get; set; }
        public long Rejected { get; set; }

        public async Task<(Envelope Env, ReadOnlyMemory<byte>? Payload)?> ReceiveAsync(CancellationToken ct)
        {
            var buf = new MemoryStream();
            var chunk = new byte[64 * 1024];
            while (true)
            {
                var r = await ws.ReceiveAsync(chunk, ct);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                buf.Write(chunk, 0, r.Count);
                if (buf.Length > 64 * 1024 * 1024) throw new FormatException("Message too large.");
                if (!r.EndOfMessage) continue;
                var data = buf.ToArray();
                if (r.MessageType == WebSocketMessageType.Text)
                    return (Envelope.Parse(Encoding.UTF8.GetString(data)), null);
                var (h, payload) = BinaryFrame.Unpack(data);
                return (h, payload);
            }
        }

        public Task SendRawAsync<T>(string type, T body) => SendEnvAsync(Envelope.Create(type, Interlocked.Increment(ref _outSeq), "desktop", body), sign: false);

        public Task SendAsync<T>(string type, T body) => SendEnvAsync(Envelope.Create(type, Interlocked.Increment(ref _outSeq), "desktop", body), sign: true);

        private async Task SendEnvAsync(Envelope e, bool sign)
        {
            if (sign) LinkCrypto.Sign(e, Key ?? throw new InvalidOperationException("No session key."));
            var bytes = Encoding.UTF8.GetBytes(e.Serialize());
            await _send.WaitAsync();
            try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { _send.Release(); }
        }

        public async Task FailAsync(string code, string msg)
        {
            try
            {
                await SendRawAsync(MsgType.Error, new ErrorBody(code, msg));
                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, code, CancellationToken.None);
            }
            catch (WebSocketException) { }
        }

        public async Task CloseAsync(string reason)
        {
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, CancellationToken.None); }
            catch (Exception) { }
        }
    }
}
