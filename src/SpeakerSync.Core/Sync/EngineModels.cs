using SpeakerSync.Core.Audio;

namespace SpeakerSync.Core.Sync;

public enum PlaybackState
{
    Stopped,
    Playing,
    Paused,
}

public enum OutputHealth
{
    Idle,
    Connecting,
    Playing,
    Paused,
    Error,
}

/// <summary>某个已选输出设备的实时快照，供界面刷新状态、电平表和漂移信息。</summary>
public sealed record OutputSnapshot(
    string DeviceId,
    bool Attached,
    OutputHealth Health,
    double BufferedMs,
    double CorrectionPpm,
    long UnderrunFrames,
    int Peak,
    string? Error,
    int TrimMs,
    float GainDb,
    OutputChannelMode Channel = OutputChannelMode.Stereo);

public sealed record OutputConfig(
    string DeviceId,
    string DeviceName,
    int TrimMs,
    float GainDb,
    OutputChannelMode Channel = OutputChannelMode.Stereo);
