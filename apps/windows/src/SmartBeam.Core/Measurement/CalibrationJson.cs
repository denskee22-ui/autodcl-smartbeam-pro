using System.Text.Json;

namespace SmartBeam.Core.Measurement;

public static class CalibrationJson
{
    private static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Serialize(StationCalibration c) => JsonSerializer.Serialize(c, Opts);
    public static StationCalibration Deserialize(string json) => JsonSerializer.Deserialize<StationCalibration>(json, Opts)!;
    public static string SerializeAny<T>(T value) => JsonSerializer.Serialize(value, Opts);
    public static T? DeserializeAny<T>(string json) => JsonSerializer.Deserialize<T>(json, Opts);
}
