using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.Core.Sources;

/// <summary>
/// Windows 系统声音回环音源（WASAPI Loopback）：捕获指定播放设备上正在播放的混音，
/// 转换为 48 kHz / 16-bit / 立体声后送入同步引擎。捕获端应排除在输出之外，避免回授。
/// </summary>
public sealed class LoopbackSource : IAudioSource
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly MMDevice _device;
    private readonly BufferedWaveProvider _rawBuffer;
    private readonly ISampleProvider _pipeline;
    private readonly int _prebufferBytes;
    private float[] _floatScratch = new float[4096 * 2];

    private WasapiLoopbackCapture? _capture;
    private volatile bool _stopRequested;
    private bool _primed;
    private long _zeroSinceTicks;
    private long _positionFrames;
    private bool _disposed;

    public LoopbackSource(string captureDeviceId, string captureDeviceName)
    {
        if (string.IsNullOrWhiteSpace(captureDeviceId))
            throw new AudioSourceException(Loc.ErrNoDefaultCaptureDevice);

        CaptureDeviceId = captureDeviceId;
        CaptureDeviceName = captureDeviceName;

        try
        {
            _enumerator = new MMDeviceEnumerator();
            _device = _enumerator.GetDevice(captureDeviceId);
            if (_device.State != DeviceState.Active)
                throw new AudioSourceException(Loc.ErrCaptureUnavailable);

            _capture = CreateCapture();
            WaveFormat format = _capture.WaveFormat;
            SourceSampleRate = format.SampleRate;
            SourceChannels = format.Channels;

            _rawBuffer = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromMilliseconds(500),
                DiscardOnBufferOverflow = true,
                ReadFully = true,
            };

            ISampleProvider samples = ToFloatSampleProvider(_rawBuffer);
            if (SourceChannels != 2) samples = new StereoConvertSampleProvider(samples);
            if (SourceSampleRate != PcmFormat.SampleRate)
                samples = new WdlResamplingSampleProvider(samples, PcmFormat.SampleRate);
            _pipeline = samples;

            _prebufferBytes = Math.Clamp(
                (int)(format.AverageBytesPerSecond * 0.04), // 40 ms 预缓冲，吸收回环数据包的抖动
                format.BlockAlign,
                Math.Max(format.BlockAlign, format.AverageBytesPerSecond / 4));
        }
        catch (AudioSourceException)
        {
            throw;
        }
        catch (Exception ex)
        {
            try { _capture?.Dispose(); } catch { }
            try { _enumerator?.Dispose(); } catch { }
            throw new AudioSourceException(Loc.ErrInitLoopback(ex.Message), ex);
        }
    }

    public string CaptureDeviceId { get; }
    public string CaptureDeviceName { get; }
    public int SourceSampleRate { get; }
    public int SourceChannels { get; }

    public string Name => Loc.LoopbackName;
    public string Detail => Loc.LoopbackDetail(CaptureDeviceName);
    public AudioSourceKind Kind => AudioSourceKind.SystemLoopback;
    public bool CanSeek => false;
    public bool IsLive => true;
    public long? TotalFrames => null;
    public long PositionFrames => Interlocked.Read(ref _positionFrames);

    public event Action<string>? Failed;

    private static ISampleProvider ToFloatSampleProvider(IWaveProvider provider)
    {
        WaveFormat format = provider.WaveFormat;
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (format.Encoding == WaveFormatEncoding.Extensible && format.BitsPerSample == 32);
        if (isFloat) return new WaveToSampleProvider(provider);

        return format.BitsPerSample switch
        {
            8 => new Pcm8BitToSampleProvider(provider),
            16 => new Pcm16BitToSampleProvider(provider),
            24 => new Pcm24BitToSampleProvider(provider),
            32 => new Pcm32BitToSampleProvider(provider),
            _ => throw new AudioSourceException(Loc.ErrUnsupportedMixFormat(format.BitsPerSample, format.Encoding.ToString())),
        };
    }

    private WasapiLoopbackCapture CreateCapture()
    {
        var capture = new WasapiLoopbackCapture(_device);
        capture.DataAvailable += OnDataAvailable;
        capture.RecordingStopped += OnRecordingStopped;
        return capture;
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_disposed || !ReferenceEquals(sender, _capture)) return;
        if (e.BytesRecorded <= 0) return;
        try
        {
            _rawBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
        }
        catch
        {
            // 捕获线程上的异常不应导致进程崩溃。
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed || !ReferenceEquals(sender, _capture)) return;
        if (_stopRequested) return;

        string message = e.Exception != null
            ? Loc.LoopbackInterrupted(e.Exception.Message)
            : Loc.LoopbackInterruptedGeneric;
        Failed?.Invoke(message);
    }

    private void StartCaptureInternal()
    {
        if (_disposed) return;
        if (_capture == null) _capture = CreateCapture();
        _stopRequested = false;
        try
        {
            _capture.StartRecording();
        }
        catch (Exception ex)
        {
            try { _capture?.Dispose(); } catch { }
            _capture = null;
            throw new AudioSourceException(Loc.ErrStartLoopback(ex.Message), ex);
        }
    }

    private void StopCaptureInternal()
    {
        _stopRequested = true;
        WasapiLoopbackCapture? capture = _capture;
        _capture = null;
        if (capture == null) return;
        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        try { capture.StopRecording(); } catch { }
        try { capture.Dispose(); } catch { }
    }

    public int Read(short[] buffer, int offsetSamples, int frames)
    {
        if (_disposed || frames <= 0) return 0;

        int destSamples = frames * 2;
        if (!_primed)
        {
            if (_rawBuffer.BufferedBytes >= _prebufferBytes)
            {
                _primed = true;
                _zeroSinceTicks = 0;
            }
            else
            {
                Array.Clear(buffer, offsetSamples, destSamples);
                Interlocked.Add(ref _positionFrames, frames);
                return frames;
            }
        }

        if (_floatScratch.Length < destSamples) _floatScratch = new float[destSamples];
        int read = _pipeline.Read(_floatScratch, 0, destSamples);
        read -= read & 1;
        for (int i = 0; i < read; i++)
            buffer[offsetSamples + i] = PcmFormat.FloatToPcm16(_floatScratch[i]);
        if (read < destSamples)
            Array.Clear(buffer, offsetSamples + read, destSamples - read);

        if (_rawBuffer.BufferedBytes == 0)
        {
            long now = Stopwatch.GetTimestamp();
            if (_zeroSinceTicks == 0) _zeroSinceTicks = now;
            else if (Stopwatch.GetElapsedTime(_zeroSinceTicks, now).TotalMilliseconds > 300)
            {
                _primed = false;
                _zeroSinceTicks = 0;
            }
        }
        else
        {
            _zeroSinceTicks = 0;
        }

        Interlocked.Add(ref _positionFrames, frames);
        return frames;
    }

    public void Seek(long frame)
    {
        // 实时流不可定位。
    }

    public void Start()
    {
        if (_disposed) return;
        _rawBuffer.ClearBuffer();
        _primed = false;
        Interlocked.Exchange(ref _positionFrames, 0);
        StartCaptureInternal();
    }

    public void Pause()
    {
        StopCaptureInternal();
        _primed = false;
    }

    public void Resume()
    {
        if (_disposed) return;
        _rawBuffer.ClearBuffer();
        _primed = false;
        StartCaptureInternal();
    }

    public void Stop()
    {
        StopCaptureInternal();
        _rawBuffer.ClearBuffer();
        _primed = false;
        Interlocked.Exchange(ref _positionFrames, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCaptureInternal();
        try { _enumerator.Dispose(); } catch { }
        try { _device.Dispose(); } catch { }
    }
}
