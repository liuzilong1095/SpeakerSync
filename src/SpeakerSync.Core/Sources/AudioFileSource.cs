using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.Core.Sources;

/// <summary>
/// 本地音频文件音源：使用 NAudio 解码（WAV/MP3/AIFF 内置解码器，M4A/AAC/WMA/FLAC 等走系统 Media Foundation），
/// 再统一转换为 48 kHz / 16-bit / 立体声。
/// </summary>
public sealed class AudioFileSource : IAudioSource
{
    public static readonly string[] SupportedExtensions =
    {
        ".wav", ".mp3", ".flac", ".m4a", ".aac", ".wma", ".aiff", ".aif", ".mp4",
    };

    private readonly string _path;
    private AudioFileReader? _reader;
    private ISampleProvider? _pipeline;
    private float[] _floatScratch = Array.Empty<float>();
    private long _positionFrames;
    private long _totalFrames;
    private bool _disposed;

    public AudioFileSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new AudioSourceException(Loc.ErrNoAudioFile);
        _path = Path.GetFullPath(path);
        if (!File.Exists(_path)) throw new AudioSourceException(Loc.ErrAudioFileNotFound(_path));

        string ext = Path.GetExtension(_path).ToLowerInvariant();
        if (!SupportedExtensions.Contains(ext))
            throw new AudioSourceException(Loc.ErrUnsupportedFormat(ext));

        FilePath = _path;
        FileExtension = ext.TrimStart('.').ToUpperInvariant();
        OpenPipeline(0);
    }

    public string FilePath { get; }
    public string FileExtension { get; }
    public int SourceSampleRate { get; private set; }
    public int SourceChannels { get; private set; }

    public string Name => Path.GetFileName(FilePath);
    public string Detail
    {
        get
        {
            string channelText = SourceChannels switch
            {
                1 => Loc.DetailMono,
                2 => Loc.DetailStereo,
                _ => Loc.DetailChannels(SourceChannels),
            };
            return $"{FileExtension} · {SourceSampleRate / 1000.0:0.#} kHz · {channelText}";
        }
    }

    public AudioSourceKind Kind => AudioSourceKind.File;
    public bool CanSeek => true;
    public bool IsLive => false;
    public long? TotalFrames => _totalFrames > 0 ? _totalFrames : null;
    public long PositionFrames => _positionFrames;
    public TimeSpan Duration => TimeSpan.FromSeconds((_totalFrames > 0 ? _totalFrames : 0) / (double)PcmFormat.SampleRate);

    public event Action<string>? Failed
    {
        add { }
        remove { }
    }

    public int Read(short[] buffer, int offsetSamples, int frames)
    {
        if (_disposed || _pipeline == null || frames <= 0) return 0;

        int neededSamples = frames * 2;
        if (_floatScratch.Length < neededSamples) _floatScratch = new float[neededSamples];

        int gotFrames = 0;
        while (gotFrames < frames)
        {
            int wantSamples = (frames - gotFrames) * 2;
            int read = _pipeline.Read(_floatScratch, 0, wantSamples);
            read -= read & 1;
            if (read <= 0) break;

            int readFrames = read / 2;
            int dest = offsetSamples + gotFrames * 2;
            for (int i = 0; i < read; i++)
                buffer[dest + i] = PcmFormat.FloatToPcm16(_floatScratch[i]);
            gotFrames += readFrames;
        }

        _positionFrames += gotFrames;
        return gotFrames;
    }

    public void Seek(long frame)
    {
        if (_disposed) return;
        if (_totalFrames > 0) frame = Math.Clamp(frame, 0, _totalFrames);
        else frame = Math.Max(0, frame);
        OpenPipeline(frame);
        _positionFrames = frame;
    }

    public void Start() { }
    public void Pause() { }
    public void Resume() { }

    public void Stop()
    {
        if (_disposed) return;
        Seek(0);
    }

    private void OpenPipeline(long startFrame)
    {
        DisposeReader();
        try
        {
            var reader = new AudioFileReader(_path);
            SourceSampleRate = reader.WaveFormat.SampleRate;
            SourceChannels = reader.WaveFormat.Channels;
            if (_totalFrames <= 0)
            {
                double seconds = reader.TotalTime.TotalSeconds;
                _totalFrames = (long)Math.Round(seconds * PcmFormat.SampleRate);
            }

            if (startFrame > 0)
            {
                double seconds = startFrame / (double)PcmFormat.SampleRate;
                if (seconds > reader.TotalTime.TotalSeconds) seconds = Math.Max(0, reader.TotalTime.TotalSeconds - 0.001);
                reader.CurrentTime = TimeSpan.FromSeconds(seconds);
            }

            _reader = reader;
            ISampleProvider pipeline = reader;
            if (SourceChannels != 2) pipeline = new StereoConvertSampleProvider(pipeline);
            if (SourceSampleRate != PcmFormat.SampleRate)
                pipeline = new WdlResamplingSampleProvider(pipeline, PcmFormat.SampleRate);
            _pipeline = pipeline;
        }
        catch (Exception ex) when (ex is not AudioSourceException)
        {
            DisposeReader();
            throw new AudioSourceException(Loc.ErrDecodeFile(FileExtension, ex.Message), ex);
        }
    }

    private void DisposeReader()
    {
        _pipeline = null;
        if (_reader != null)
        {
            try { _reader.Dispose(); } catch { /* 忽略释放异常 */ }
            _reader = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeReader();
    }
}
