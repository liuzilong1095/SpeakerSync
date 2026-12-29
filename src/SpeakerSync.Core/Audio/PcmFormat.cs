using NAudio.Wave;

namespace SpeakerSync.Core.Audio;

/// <summary>
/// 引擎内部统一的 PCM 格式：48 kHz / 16-bit / 立体声。
/// 所有音源都先转换到这个格式，所有扬声器输出流也使用这个格式。
/// </summary>
public static class PcmFormat
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int BitsPerSample = 16;
    public const int BytesPerSample = BitsPerSample / 8;
    public const int BytesPerFrame = BytesPerSample * Channels;

    public static WaveFormat WaveFormat { get; } = new(SampleRate, BitsPerSample, Channels);

    public static short FloatToPcm16(float sample)
    {
        float v = sample * 32767f;
        if (v >= 32767f) return short.MaxValue;
        if (v <= -32768f) return short.MinValue;
        return (short)v;
    }

    public static short ClampToPcm16(float value)
    {
        if (value >= short.MaxValue) return short.MaxValue;
        if (value <= short.MinValue) return short.MinValue;
        return (short)value;
    }
}
