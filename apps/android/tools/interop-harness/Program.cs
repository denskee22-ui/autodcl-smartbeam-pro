// Desktop half of the Android ⇄ desktop interoperability test.
// Usage: dotnet run -- <invite-file>   (writes the pairing URI there, then waits for the device)
// Exit code 0 = every check passed. Used by apps/android/scripts/interop-test.ps1.
using System.Net;
using System.Text.Json.Nodes;
using SmartBeam.Core.Measurement;
using SmartBeam.Link;

var inviteFile = args.Length > 0 ? args[0] : throw new ArgumentException("invite file path required");
var failures = new List<string>();
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) failures.Add(what); }

var store = new InMemoryPairedDeviceStore();
await using var server = new DeviceLinkServer(store, LinkCertificates.CreateSelfSigned());
server.Log += (_, m) => Console.WriteLine("  [server] " + m);
await server.StartAsync(0, IPAddress.Loopback);

var connections = new SemaphoreSlim(0);
server.DeviceConnected += (_, id) => { Console.WriteLine($"  device connected: {id}"); connections.Release(); };
var frames = new System.Collections.Concurrent.ConcurrentQueue<MeasurementFrame>();
server.FrameArrived += (_, f) => frames.Enqueue(f);

var invite = server.CreateInvite("127.0.0.1", "Interop PC");
File.WriteAllText(inviteFile, invite.ToUri());
Console.WriteLine("Invite written. Waiting for the Android link client…");

async Task<MeasurementFrame?> Capture(string purpose)
{
    var id = Guid.NewGuid().ToString("N");
    var tcs = new TaskCompletionSource<MeasurementFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
    void H(object? s, MeasurementFrame f) { if (f.CommandId == id) tcs.TrySetResult(f); }
    server.FrameArrived += H;
    try
    {
        await server.SendCommandAsync("capture_measurement", new JsonObject { ["purpose"] = purpose, ["count"] = 1 }, id);
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    catch (TimeoutException) { return null; }
    finally { server.FrameArrived -= H; }
}

try
{
    // ---- 1. pairing + first connection ----
    Check(await connections.WaitAsync(TimeSpan.FromSeconds(120)), "device paired and authenticated with the one-time token");
    Check(store.Get("android-interop") is not null, "device secret stored on the desktop");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    while ((server.Capabilities is null || server.LastTelemetry is null) && sw.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(50);
    Check(server.Capabilities is { HasLidar: false, Model: "synthetic" }, "capabilities received (no LiDAR reported)");
    Check(server.LastTelemetry is { Pose.PitchDeg: 0.5, ExposureLocked: true }, "telemetry received and verified (pose, lock flags)");

    // ---- 2. capture answered with the matching commandId and intact pixels ----
    var f = await Capture("beam");
    Check(f is not null, "capture_measurement answered by a frame carrying the command's commandId");
    if (f is not null)
    {
        Check(f.Image.Width == 64 && f.Image.Height == 48 && !f.Image.IsLinear, "frame decoded as 64×48 gray8_srgb (not linear)");
        Check(Math.Abs(f.Image[10, 5] - 40 / 255f) < 1e-6, "pixel values intact (payload SHA-256 accepted)");
        Check(f.Origin == DataOrigin.Device && f.DeviceId == "android-interop", "frame labelled DataOrigin.Device with the device id");
        Check(f.Intrinsics is { Fx: 50 }, "device-reported intrinsics passed through");
    }

    // ---- 3. live stream: frames without commandId, never mistaken for a capture ----
    while (frames.TryDequeue(out _)) { }
    await server.SendCommandAsync("start_measurement_stream", new JsonObject { ["fps"] = 2 });
    sw.Restart();
    while (frames.Count < 3 && sw.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(50);
    var streamed = frames.ToArray();
    Check(streamed.Length >= 3 && streamed.All(x => x.CommandId is null), "start_measurement_stream delivered frames without a commandId");
    await server.SendCommandAsync("stop_measurement_stream");

    // ---- 4. reconnect with the stored secret (no token) ----
    Check(await connections.WaitAsync(TimeSpan.FromSeconds(30)), "device reconnected with its stored secret");
    var f2 = await Capture("reference");
    Check(f2 is not null, "capture after reconnect");
    Check(server.Status?.MessagesRejected == 0, "no device messages rejected (MAC, sequence, device id)");
}
catch (Exception ex) { Check(false, "harness exception: " + ex.Message); }

await Task.Delay(1000);
Console.WriteLine(failures.Count == 0 ? "INTEROP: ALL CHECKS PASSED" : $"INTEROP: {failures.Count} CHECK(S) FAILED");
return failures.Count == 0 ? 0 : 1;
