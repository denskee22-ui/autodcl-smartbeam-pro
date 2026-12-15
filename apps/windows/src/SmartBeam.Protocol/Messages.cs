using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SmartBeam.Protocol;

/// <summary>Wire protocol constants. Specification: shared/protocol/PROTOCOL.md.</summary>
public static class ProtocolInfo
{
    public const int Version = 1;
    public const string WebSocketPath = "/ws/v1";
    public const int DefaultPort = 47820;
    public const string QrScheme = "smartbeam";
}

public static class MsgType
{
    public const string Hello = "hello";
    public const string PairOk = "pair_ok";
    public const string Challenge = "challenge";
    public const string Auth = "auth";
    public const string AuthOk = "auth_ok";
    public const string Error = "error";
    public const string Telemetry = "telemetry";
    public const string Capabilities = "capabilities";
    public const string Frame = "frame";
    public const string Command = "command";
    public const string Ack = "ack";
    public const string Ping = "ping";
    public const string Pong = "pong";
}

/// <summary>Envelope for every text message and the header of every binary message.</summary>
public sealed class Envelope
{
    [JsonPropertyName("v")] public int V { get; set; } = ProtocolInfo.Version;
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("seq")] public long Seq { get; set; }
    /// <summary>Sender clock, Unix epoch milliseconds (UTC).</summary>
    [JsonPropertyName("ts")] public long Ts { get; set; }
    [JsonPropertyName("dev")] public string Dev { get; set; } = "";
    /// <summary>Body as a JSON TEXT string, so the MAC covers exact bytes independent of serializer formatting.</summary>
    [JsonPropertyName("body")] public string Body { get; set; } = "{}";
    /// <summary>Base64 HMAC-SHA256 with the session key; absent only during the handshake.</summary>
    [JsonPropertyName("mac")] public string? Mac { get; set; }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static Envelope Parse(string json) => JsonSerializer.Deserialize<Envelope>(json, Json) ?? throw new FormatException("Empty envelope.");

    public T? BodyAs<T>() => JsonSerializer.Deserialize<T>(Body, Json);
    public static string ToBody<T>(T value) => JsonSerializer.Serialize(value, Json);

    public static Envelope Create<T>(string type, long seq, string dev, T body) => new()
    {
        Type = type, Seq = seq, Dev = dev, Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Body = ToBody(body),
    };
}

public sealed record HelloBody(int Protocol, string DeviceId, string DeviceModel, string AppVersion, string? PairingToken, string ClientNonce, string? DeviceName = null);
public sealed record PairOkBody(string DeviceSecret);
public sealed record ChallengeBody(string ServerNonce);
public sealed record AuthBody(string Proof);
public sealed record AuthOkBody(string SessionId, long ServerTime);
public sealed record ErrorBody(string Code, string Message);

public sealed record PoseBody(double PitchDeg, double RollDeg, double YawDeg, double RotationRateDegPerS, double UserAccelG, double GravityX, double GravityY, double GravityZ);

public sealed record TelemetryBody(
    PoseBody Pose,
    string TrackingState,          // ARKit: normal | limited:<reason> | notAvailable | off
    double? LidarScreenDistanceMm,
    double? LidarConfidence,       // fraction of high-confidence samples in the centre region
    double? BatteryLevel,
    string? ThermalState,
    double? ExposureDurationS,
    double? Iso,
    double? LensPosition,
    bool ExposureLocked,
    bool FocusLocked,
    bool WhiteBalanceLocked);

public sealed record CapabilitiesBody(
    string Model, string SystemVersion, bool HasLidar, bool SupportsSceneDepth, bool SupportsRaw, int MaxBracketCount,
    double MinIso, double MaxIso, double MinExposureS, double MaxExposureS, string[] Lenses, int MaxWidth, int MaxHeight);

/// <summary>Header body for binary frame messages. Stream "preview" frames must never be used for measurement.</summary>
public sealed record FrameBody(
    string Stream,                 // "preview" | "measurement"
    string Format,                 // "jpeg" | "gray8_srgb" | "gray16le_linear"
    int Width, int Height,
    double ExposureDurationS, double Iso, bool Linear, double ClipLevel,
    bool ExposureLocked, bool FocusLocked, bool WhiteBalanceLocked,
    PoseBody Pose,
    double[]? Intrinsics,          // fx, fy, cx, cy in pixels of this frame
    double[]? Distortion,          // k1, k2, p1, p2, k3 when known
    double? LidarScreenDistanceMm,
    long CaptureTimestampNs,       // device monotonic clock
    string PayloadSha256,
    string? CommandId = null);     // set when the frame answers a capture_measurement command (its commandId); null for streamed frames

public sealed record CommandBody(string Name, JsonObject? Args = null, string? CommandId = null);
