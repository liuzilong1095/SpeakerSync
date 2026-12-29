using NAudio.Wave;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Sources;

namespace SpeakerSync.Tests;

public class SourceTests : IDisposable
{
    private readonly string _tempDir;

    public SourceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SpeakerSyncTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string WriteWav(string name, int sampleRate, int channels, double seconds, double freq)
    {
        string path = Path.Combine(_tempDir, name);
        int frames = (int)(sampleRate * seconds);
        var data = new short[frames * channels];
        for (int f = 0; f < frames; f++)
        {
            short v = (short)(9000 * Math.Sin(2 * Math.PI * freq * f / sampleRate));
            for (int c = 0; c < channels; c++) data[f * channels + c] = v;
        }
        using var writer = new WaveFileWriter(path, new WaveFormat(sampleRate, 16, channels));
        writer.WriteSamples(data, 0, data.Length);
        return path;
    }

    [Fact]
    public void TestTone_Is440HzStereoWithFadeIn()
    {
        using var source = new TestToneSource();
        var buffer = new short[48000 * 2];
        Assert.Equal(48000, source.Read(buffer, 0, 48000));

        Assert.Equal(0, buffer[0]); // 起点从 0 淡入，首采样为 0
        Assert.Equal(buffer[2 * 100], buffer[2 * 100 + 1]);
        Assert.True(Math.Abs((int)buffer[2 * 100]) > 0);

        int crossings = 0;
        int peak = 0;
        for (int f = 1; f < 48000; f++)
        {
            short prev = buffer[(f - 1) * 2];
            short cur = buffer[f * 2];
            if (prev <= 0 && cur > 0) crossings++;
            peak = Math.Max(peak, Math.Abs((int)cur));
        }

        Assert.InRange(crossings, 438, 442);
        Assert.InRange(peak, 7100, 7300);
        Assert.Equal(48000, source.PositionFrames);
        Assert.Null(source.TotalFrames);
        Assert.False(source.CanSeek);

        source.Stop();
        Assert.Equal(0, source.PositionFrames);
    }

    [Fact]
    public void AudioFile_Resamples44kStereoTo48k()
    {
        string path = WriteWav("music_44k.wav", 44100, 2, 1.0, 330);
        using var source = new AudioFileSource(path);

        Assert.Equal(44100, source.SourceSampleRate);
        Assert.Equal(2, source.SourceChannels);
        Assert.Equal(48000, source.TotalFrames);
        Assert.True(source.CanSeek);

        var buffer = new short[4096 * 2];
        long total = 0;
        double sumSquares = 0;
        int read;
        while ((read = source.Read(buffer, 0, 4096)) > 0)
        {
            total += read;
            for (int i = 0; i < read * 2; i++) sumSquares += (double)buffer[i] * buffer[i];
        }

        Assert.InRange(total, 48000 - 480, 48000 + 480);
        Assert.True(Math.Sqrt(sumSquares / (total * 2)) > 3000);

        source.Seek(24000);
        Assert.Equal(24000, source.PositionFrames);
        Assert.True(source.Read(buffer, 0, 2400) > 0);
        Assert.True(source.PositionFrames > 24000);

        source.Stop();
        Assert.Equal(0, source.PositionFrames);
    }

    [Fact]
    public void AudioFile_Mono22k_IsConvertedToStereo()
    {
        string path = WriteWav("mono_22k.wav", 22050, 1, 0.5, 440);
        using var source = new AudioFileSource(path);

        Assert.Equal(1, source.SourceChannels);
        var buffer = new short[2400 * 2];
        int read = source.Read(buffer, 0, 2400);
        Assert.True(read > 0);
        for (int f = 0; f < read; f++)
            Assert.Equal(buffer[f * 2], buffer[f * 2 + 1]);
    }

    [Fact]
    public void AudioFile_UnsupportedOrMissing_Throws()
    {
        Assert.Throws<AudioSourceException>(() => new AudioFileSource(Path.Combine(_tempDir, "missing.wav")));

        string txt = Path.Combine(_tempDir, "notes.txt");
        File.WriteAllText(txt, "hello");
        Assert.Throws<AudioSourceException>(() => new AudioFileSource(txt));

        string broken = Path.Combine(_tempDir, "broken.wav");
        File.WriteAllBytes(broken, new byte[] { 1, 2, 3, 4, 5 });
        Assert.Throws<AudioSourceException>(() => new AudioFileSource(broken));
    }

    [Fact]
    public void StereoConvert_MapsMonoAndMultichannel()
    {
        var mono = new ArraySampleProvider(new[] { 0.25f, -0.5f }, 1, 48000);
        var stereo = new StereoConvertSampleProvider(mono);
        var output = new float[4];
        Assert.Equal(4, stereo.Read(output, 0, 4));
        Assert.Equal(new[] { 0.25f, 0.25f, -0.5f, -0.5f }, output);

        var quad = new ArraySampleProvider(new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f }, 4, 48000);
        var converted = new StereoConvertSampleProvider(quad);
        Assert.Equal(4, converted.Read(output, 0, 4));
        Assert.Equal(new[] { 0.1f, 0.2f, 0.5f, 0.6f }, output);
    }

    private sealed class ArraySampleProvider : ISampleProvider
    {
        private readonly float[] _data;
        private int _pos;
        public ArraySampleProvider(float[] data, int channels, int rate)
        {
            _data = data;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        }
        public WaveFormat WaveFormat { get; }
        public int Read(float[] buffer, int offset, int count)
        {
            int n = Math.Min(count, _data.Length - _pos);
            Array.Copy(_data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
    }
}
