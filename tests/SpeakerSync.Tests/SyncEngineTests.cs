using NAudio.Wave;
using SpeakerSync.Core.Sources;
using SpeakerSync.Core.Sync;
using PlaybackState = SpeakerSync.Core.Sync.PlaybackState;

namespace SpeakerSync.Tests;

public class SyncEngineTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _wavPath;

    public SyncEngineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SpeakerSyncEngineTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _wavPath = Path.Combine(_tempDir, "tone_3s.wav");
        var fmt = new WaveFormat(48000, 16, 2);
        using var writer = new WaveFileWriter(_wavPath, fmt);
        var data = new short[48000 * 3 * 2];
        for (int f = 0; f < 48000 * 3; f++)
        {
            short v = (short)(8000 * Math.Sin(2 * Math.PI * 440 * f / 48000));
            data[f * 2] = v;
            data[f * 2 + 1] = v;
        }
        writer.WriteSamples(data, 0, data.Length);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void PlayWithoutOutputs_WaitsAndFreezesPosition_ThenStopResets()
    {
        using var engine = new SyncEngine();
        using var source = new AudioFileSource(_wavPath);
        engine.SetSource(source);
        engine.Seek(48000);

        engine.Play();
        Assert.Equal(PlaybackState.Playing, engine.State);
        Assert.True(engine.IsWaitingForDevices);
        Assert.Equal(48000, engine.PositionFrames);

        Thread.Sleep(180);
        Assert.Equal(48000, engine.PositionFrames); // 没有可用扬声器时不推进

        engine.Pause();
        Assert.Equal(PlaybackState.Paused, engine.State);
        Assert.Equal(48000, engine.PositionFrames);

        engine.Resume();
        Assert.Equal(PlaybackState.Playing, engine.State);
        Assert.True(engine.IsWaitingForDevices);
        Assert.Equal(48000, engine.PositionFrames);

        engine.Stop();
        Assert.Equal(PlaybackState.Stopped, engine.State);
        Assert.Equal(0, engine.PositionFrames);
    }

    [Fact]
    public void SeekWhilePaused_UpdatesPausedPosition()
    {
        using var engine = new SyncEngine();
        using var source = new AudioFileSource(_wavPath);
        engine.SetSource(source);

        engine.Play();
        Thread.Sleep(50);
        engine.Pause();
        engine.Seek(96000);
        Assert.Equal(PlaybackState.Paused, engine.State);
        Assert.Equal(96000, engine.PositionFrames);

        engine.Resume();
        Assert.Equal(PlaybackState.Playing, engine.State);
        Assert.Equal(96000, engine.PositionFrames);
        engine.Stop();
    }

    [Fact]
    public void Snapshots_ForDesiredOutputs_ReflectIdleStateWhenStopped()
    {
        using var engine = new SyncEngine();
        using var source = new TestToneSource();
        engine.SetSource(source);
        var device = new SpeakerSync.Core.Devices.DeviceInfo
        {
            Id = "fake-device",
            Name = "Fake Speaker",
            AdapterName = "Test",
        };
        engine.AddOutput(device, 120, -3f);

        var snap = Assert.Single(engine.GetOutputSnapshots());
        Assert.False(snap.Attached);
        Assert.Equal(OutputHealth.Idle, snap.Health);
        Assert.Equal(120, snap.TrimMs);
        Assert.Equal(-3f, snap.GainDb);

        engine.RemoveOutput("fake-device");
        Assert.Empty(engine.GetOutputSnapshots());
    }

    [Fact]
    public void Snapshots_TrackChannelModeAndUpdateWhileStopped()
    {
        using var engine = new SyncEngine();
        var device = new SpeakerSync.Core.Devices.DeviceInfo
        {
            Id = "fake-channel-device",
            Name = "Left Speaker",
            AdapterName = "Test",
        };

        engine.AddOutput(device, 120, -3f, SpeakerSync.Core.Audio.OutputChannelMode.Left);
        var snap = Assert.Single(engine.GetOutputSnapshots());
        Assert.Equal(SpeakerSync.Core.Audio.OutputChannelMode.Left, snap.Channel);
        Assert.Equal(120, snap.TrimMs);
        Assert.Equal(-3f, snap.GainDb);

        engine.UpdateOutput("fake-channel-device", 120, -3f, SpeakerSync.Core.Audio.OutputChannelMode.Right);
        snap = Assert.Single(engine.GetOutputSnapshots());
        Assert.Equal(SpeakerSync.Core.Audio.OutputChannelMode.Right, snap.Channel);
        Assert.Equal(120, snap.TrimMs);
        Assert.Equal(-3f, snap.GainDb);

        engine.UpdateOutput("fake-channel-device", 120, -3f, SpeakerSync.Core.Audio.OutputChannelMode.Mono);
        Assert.Equal(SpeakerSync.Core.Audio.OutputChannelMode.Mono, Assert.Single(engine.GetOutputSnapshots()).Channel);

        // 默认参数保持立体声，兼容旧调用
        engine.AddOutput(device, 0, 0f);
        Assert.Equal(SpeakerSync.Core.Audio.OutputChannelMode.Stereo, Assert.Single(engine.GetOutputSnapshots()).Channel);
    }
}
