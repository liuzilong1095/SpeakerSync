using NAudio.Wave;

namespace SpeakerSync.Core.Audio;

/// <summary>
/// 把任意声道数的采样流转换为立体声：单声道复制到左右声道，双声道直通，
/// 多声道取前两声道（通常是 FL / FR）。
/// </summary>
public sealed class StereoConvertSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _sourceChannels;
    private float[] _scratch = Array.Empty<float>();

    public StereoConvertSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _sourceChannels = source.WaveFormat.Channels;
        if (_sourceChannels <= 0) throw new ArgumentException(Localization.Loc.ErrInvalidChannels, nameof(source));
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int framesWanted = count / 2;
        if (framesWanted <= 0) return 0;

        if (_sourceChannels == 2)
        {
            int read = _source.Read(buffer, offset, framesWanted * 2);
            return read - (read % 2);
        }

        int needed = framesWanted * _sourceChannels;
        if (_scratch.Length < needed) _scratch = new float[needed];
        int sourceRead = _source.Read(_scratch, 0, needed);
        int framesRead = sourceRead / _sourceChannels;

        for (int f = 0; f < framesRead; f++)
        {
            int si = f * _sourceChannels;
            if (_sourceChannels == 1)
            {
                float v = _scratch[si];
                buffer[offset + f * 2] = v;
                buffer[offset + f * 2 + 1] = v;
            }
            else
            {
                buffer[offset + f * 2] = _scratch[si];
                buffer[offset + f * 2 + 1] = _scratch[si + 1];
            }
        }

        return framesRead * 2;
    }
}
