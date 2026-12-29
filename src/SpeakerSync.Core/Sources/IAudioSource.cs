namespace SpeakerSync.Core.Sources;

public enum AudioSourceKind
{
    File,
    SystemLoopback,
    TestTone,
}

/// <summary>
/// 音频输入源。Read 始终输出引擎统一格式（48 kHz / 16-bit / 立体声），
/// frames 为“帧数”（每帧左右两个采样）。实时音源在无数据时必须补静音并返回请求帧数。
/// </summary>
public interface IAudioSource : IDisposable
{
    string Name { get; }
    string Detail { get; }
    AudioSourceKind Kind { get; }
    bool CanSeek { get; }
    bool IsLive { get; }
    long? TotalFrames { get; }
    long PositionFrames { get; }

    /// <summary>读取最多 frames 帧；文件源到达末尾时返回 0，实时音源总是返回 frames。</summary>
    int Read(short[] buffer, int offsetSamples, int frames);

    void Seek(long frame);

    /// <summary>播放从“停止”进入“播放”时调用（回环源在此开始捕获）。</summary>
    void Start();

    /// <summary>暂停时调用（回环源停止捕获，避免积累过期数据）。</summary>
    void Pause();

    /// <summary>从暂停恢复时调用。</summary>
    void Resume();

    /// <summary>停止播放：回环源停止捕获并清空缓冲；可定位音源回到起点。</summary>
    void Stop();

    /// <summary>实时音源在非预期情况下中断时触发（例如回环捕获设备被拔出）。</summary>
    event Action<string>? Failed;
}

public sealed class AudioSourceException : Exception
{
    public AudioSourceException(string message) : base(message) { }
    public AudioSourceException(string message, Exception inner) : base(message, inner) { }
}
