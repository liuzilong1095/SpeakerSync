using SpeakerSync.Core.Devices;
using SpeakerSync.Core.Sources;
using SpeakerSync.Core.Sync;

Console.OutputEncoding = System.Text.Encoding.UTF8;
string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "tone";
int seconds = args.Length > 1 && int.TryParse(args[1], out int s) ? s : 4;

using var service = new DeviceService();
var devices = service.GetActiveRenderDevices();
Console.WriteLine($"Active render devices: {devices.Count}");
foreach (var d in devices)
    Console.WriteLine($"  [{d.Kind}] {d.Name} | {d.AdapterName} | default={d.IsDefault}");
string? defaultId = service.GetDefaultRenderDeviceId();

if (mode == "loopselftest")
{
    LoopSelfTest.Run(defaultId!, service.GetDefaultRenderDeviceName() ?? "默认设备");
    return;
}

using var engine = new SyncEngine();
engine.StateChanged += () => Console.WriteLine($"  <state> {engine.State} waiting={engine.IsWaitingForDevices}");
engine.PlaybackCompleted += () => Console.WriteLine("  <completed>");
engine.SourceError += e => Console.WriteLine("  <source error> " + e);

IAudioSource source;
IEnumerable<DeviceInfo> outputs = devices;
if (mode == "loopback")
{
    string name = service.GetDefaultRenderDeviceName() ?? "默认设备";
    source = new LoopbackSource(defaultId!, name);
    Console.WriteLine($"Loopback: {source.Detail}");
    outputs = devices.Where(d => d.Id != defaultId);
}
else if (mode == "file")
{
    string path = args.Skip(2).FirstOrDefault(a => a.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || File.Exists(a)) ?? "test.wav";
    source = new AudioFileSource(path);
    Console.WriteLine($"File: {source.Name} | {source.Detail} | total={source.TotalFrames / 48000.0:0.00}s");
    engine.Loop = args.Contains("loop");
}
else
{
    source = new TestToneSource();
}
using (source)
{
    engine.SetSource(source);
    engine.MasterVolume = 0.4f;
    int trim = args.Contains("trim") ? 300 : 0;
    bool hotAdd = args.Contains("hotadd") && devices.Count > 1;
    bool waitFirst = args.Contains("wait");
    var initial = outputs.ToList();
    if (hotAdd) initial.RemoveAt(0);
    if (waitFirst) initial.Clear();
    bool useChannel = args.Contains("channel");
    for (int i = 0; i < initial.Count; i++)
    {
        var chMode = !useChannel ? SpeakerSync.Core.Audio.OutputChannelMode.Stereo
            : i % 4 == 0 ? SpeakerSync.Core.Audio.OutputChannelMode.Left
            : i % 4 == 1 ? SpeakerSync.Core.Audio.OutputChannelMode.Right
            : i % 4 == 2 ? SpeakerSync.Core.Audio.OutputChannelMode.Mono
            : SpeakerSync.Core.Audio.OutputChannelMode.Stereo;
        engine.AddOutput(initial[i], trim, 0f, chMode);
        Console.WriteLine($"  output {initial[i].Name} -> {chMode}");
    }
    engine.Play();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    bool didHotAdd = false, didSeek = false, didPause = false;
    while (sw.ElapsedMilliseconds < seconds * 1000)
    {
        Thread.Sleep(500);
        var snaps = engine.GetOutputSnapshots();
        Console.WriteLine($"t={sw.ElapsedMilliseconds,4}ms state={engine.State} sinks={engine.ActiveSinkCount} pos={engine.PositionFrames / 48000.0:0.00}s");
        foreach (var sn in snaps)
            Console.WriteLine($"    {sn.DeviceId[^10..]} health={sn.Health} ch={sn.Channel} buf={sn.BufferedMs:0.0}ms ppm={sn.CorrectionPpm:+0;-0} peak={sn.Peak} under={sn.UnderrunFrames} err={sn.Error}");

        if (mode == "file" && args.Contains("pause") && !didPause && sw.ElapsedMilliseconds > 1200)
        {
            didPause = true;
            engine.Pause();
            Console.WriteLine("  -- paused --");
            Thread.Sleep(600);
            Console.WriteLine($"  paused pos={engine.PositionFrames / 48000.0:0.00}s state={engine.State}");
            engine.Resume();
            Console.WriteLine("  -- resumed --");
        }
        if (mode == "file" && args.Contains("seek") && !didSeek && sw.ElapsedMilliseconds > 1000)
        {
            didSeek = true;
            engine.Seek(48000 * 2);
            Console.WriteLine("  -- seek to 2.00s --");
        }
        if (mode == "tone" && args.Contains("hotremove") && !didHotAdd && sw.ElapsedMilliseconds > 1500 && devices.Count > 1)
        {
            didHotAdd = true;
            engine.RemoveOutput(devices[0].Id);
            Console.WriteLine($"  -- removed output {devices[0].Name} --");
        }
        if ((hotAdd || waitFirst) && !didHotAdd && sw.ElapsedMilliseconds > 1500 && devices.Count > 1)
        {
            didHotAdd = true;
            engine.AddOutput(devices[0], trim, 0f);
            Console.WriteLine($"  -- hot-added output {devices[0].Name} --");
        }
    }
    engine.Stop();
    Console.WriteLine("Stopped. Done.");
}
