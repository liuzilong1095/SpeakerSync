using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.Core.Sources;

/// <summary>内置 440 Hz 立体声正弦测试音，用于检查扬声器连通性与同步效果。</summary>
public sealed class TestToneSource : IAudioSource
{
    private const double Frequency = 440.0;
    private const double Amplitude = 0.22; // 约 -13 dBFS
    private const int FadeInFrames = 480;  // 10 ms

    private double _phase;
    private long _positionFrames;
    private bool _disposed;

    public string Name => Loc.TestToneName;
    public string Detail => Loc.TestToneDetail;
    public AudioSourceKind Kind => AudioSourceKind.TestTone;
    public bool CanSeek => false;
    public bool IsLive => false;
    public long? TotalFrames => null;
    public long PositionFrames => _positionFrames;

    public event Action<string>? Failed
    {
        add { }
        remove { }
    }

    public int Read(short[] buffer, int offsetSamples, int frames)
    {
        if (_disposed || frames <= 0) return 0;

        double step = 2.0 * Math.PI * Frequency / PcmFormat.SampleRate;
        for (int i = 0; i < frames; i++)
        {
            double fade = 1.0;
            long absolute = _positionFrames + i;
            if (absolute < FadeInFrames) fade = absolute / (double)FadeInFrames;
            short sample = PcmFormat.ClampToPcm16((float)(Math.Sin(_phase) * Amplitude * 32767.0 * fade));
            buffer[offsetSamples + i * 2] = sample;
            buffer[offsetSamples + i * 2 + 1] = sample;
            _phase += step;
            if (_phase >= 2.0 * Math.PI) _phase -= 2.0 * Math.PI;
        }

        _positionFrames += frames;
        return frames;
    }

    public void Seek(long frame)
    {
        // 测试音不可定位，忽略。
    }

    public void Start() { }
    public void Pause() { }
    public void Resume() { }

    public void Stop()
    {
        _phase = 0;
        _positionFrames = 0;
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
