using NAudio.Wave;

namespace SpeakerSync.Core.Audio;

/// <summary>
/// 单个输出设备的数据提供器：从环形缓冲区取 48 kHz PCM 数据，带自适应重采样伺服，
/// 用于抵消不同声卡/蓝牙设备之间的采样时钟漂移，使各设备缓冲水位长期稳定在目标值附近。
///
/// 约定：ratio = 每个输出帧消耗的源帧数。
///   - 设备时钟偏快 → 缓冲水位下降 → 减小 ratio（把源信号轻微“拉长”）→ 水位回升；
///   - 设备时钟偏慢 → 缓冲水位上升 → 增大 ratio（轻微“压缩”）→ 水位回落。
/// 校正范围 ±0.4%（±4000 ppm），远大于常见声卡 ±100 ppm 与蓝牙 ±500 ppm 的偏差。
/// </summary>
public sealed class SinkWaveProvider : IWaveProvider
{
    private const int ServoIntervalFrames = 240;      // 5 ms 更新一次伺服
    private const int FadeFrames = 240;               // 欠载恢复后的 5 ms 淡入
    private const double DefaultKp = 0.02;
    private const double DefaultMaxCorrection = 0.004; // ±4000 ppm
    private const double DefaultRatioSmoothing = 0.05;
    private const double DeadbandMs = 3.5;
    private const int LocalCapacityFrames = 2048;      // 本地取数缓冲（约 42 ms）

    private readonly PcmRingBuffer _ring;
    private readonly int _targetFrames;
    private readonly int _deadbandFrames;
    private readonly double _kp;
    private readonly double _maxCorrection;
    private readonly double _ratioSmoothing;

    private readonly short[] _local = new short[LocalCapacityFrames * PcmFormat.Channels];
    private int _localFrames;
    private int _localRead;

    private bool _primed;
    private double _curL, _curR, _nextL, _nextR;
    private double _frac;
    private double _ratio = 1.0;
    private double _displayCorrectionPpm;
    private double _servoAccumulator;
    private int _fadeRemaining;

    private short[] _outScratch = new short[4096 * PcmFormat.Channels];
    private float _gain = 1f;
    private int _channel = (int)OutputChannelMode.Stereo;
    private int _peak;
    private long _underrunFrames;

    public SinkWaveProvider(PcmRingBuffer ring, int targetFrames, float gainLinear = 1f,
        double proportionalGain = DefaultKp, double maxCorrection = DefaultMaxCorrection,
        double ratioSmoothing = DefaultRatioSmoothing, double deadbandMs = DeadbandMs)
    {
        _ring = ring ?? throw new ArgumentNullException(nameof(ring));
        if (targetFrames <= 0) throw new ArgumentOutOfRangeException(nameof(targetFrames));
        _targetFrames = targetFrames;
        _kp = proportionalGain;
        _maxCorrection = Math.Clamp(maxCorrection, 0, 0.02);
        _ratioSmoothing = Math.Clamp(ratioSmoothing, 0.01, 1.0);
        _deadbandFrames = Math.Max(8, (int)(PcmFormat.SampleRate * deadbandMs / 1000.0));
        _gain = gainLinear;
    }

    public WaveFormat WaveFormat => PcmFormat.WaveFormat;

    public int TargetFrames => _targetFrames;

    /// <summary>线性增益（1.0 = 0 dB）。可实时修改。</summary>
    public float Gain
    {
        get => Volatile.Read(ref _gain);
        set => Volatile.Write(ref _gain, Math.Clamp(value, 0f, 4f));
    }

    /// <summary>
    /// 声道输出模式：原样立体声 / 仅左声道 / 仅右声道 / 混合单声道。可实时修改，无需重建输出流。
    /// 映射发生在重采样插值之后，因此重采样伺服仍按原始立体声帧工作。
    /// </summary>
    public OutputChannelMode Channel
    {
        get => (OutputChannelMode)Volatile.Read(ref _channel);
        set => Volatile.Write(ref _channel, Enum.IsDefined(value) ? (int)value : (int)OutputChannelMode.Stereo);
    }

    /// <summary>当前重采样比率（源帧 / 输出帧）。</summary>
    public double Ratio => Volatile.Read(ref _ratio);

    /// <summary>正数表示该设备时钟比主时钟快，需要拉长（ppm，瞬时值）。</summary>
    public double CorrectionPpm => (1.0 - Volatile.Read(ref _ratio)) * 1_000_000.0;

    /// <summary>平滑后的漂移校正量，用于界面显示，避免随缓冲水位抖动而闪烁。</summary>
    public double DisplayCorrectionPpm => Volatile.Read(ref _displayCorrectionPpm);

    public long UnderrunFrames => Interlocked.Read(ref _underrunFrames);

    public int BufferedFrames => _ring.CountFrames + (_localFrames - _localRead);

    /// <summary>读取并清零自上次调用以来的峰值（PCM16 绝对值 0..32767）。</summary>
    public int ConsumePeak() => Interlocked.Exchange(ref _peak, 0);

    public int Read(byte[] buffer, int offset, int count)
    {
        int frames = count / PcmFormat.BytesPerFrame;
        if (frames <= 0)
        {
            if (count > 0) Array.Clear(buffer, offset, count);
            return count;
        }

        if (_outScratch.Length < frames * PcmFormat.Channels)
            _outScratch = new short[frames * PcmFormat.Channels];

        if (_localRead >= _localFrames) RefillLocal();
        UpdateServo(frames);

        float gain = Volatile.Read(ref _gain);
        OutputChannelMode channel = (OutputChannelMode)Volatile.Read(ref _channel);
        int peak = 0;
        long underruns = 0;
        short[] output = _outScratch;

        for (int i = 0; i < frames; i++)
        {
            if (!_primed)
            {
                if (!TryReadFrame(out double cl, out double cr) || !TryReadFrame(out double nl, out double nr))
                {
                    output[i * 2] = 0;
                    output[i * 2 + 1] = 0;
                    underruns++;
                    continue;
                }

                _curL = cl; _curR = cr; _nextL = nl; _nextR = nr;
                _frac = 0;
                _primed = true;
                _fadeRemaining = FadeFrames;
            }

            double frac = _frac;
            double l = (_curL + (_nextL - _curL) * frac) * gain;
            double r = (_curR + (_nextR - _curR) * frac) * gain;

            if (_fadeRemaining > 0)
            {
                double fade = 1.0 - _fadeRemaining / (double)FadeFrames;
                l *= fade;
                r *= fade;
                _fadeRemaining--;
            }

            switch (channel)
            {
                case OutputChannelMode.Left:
                    r = l;
                    break;
                case OutputChannelMode.Right:
                    l = r;
                    break;
                case OutputChannelMode.Mono:
                    double mono = (l + r) * 0.5;
                    l = mono;
                    r = mono;
                    break;
            }

            short sl = PcmFormat.ClampToPcm16((float)l);
            short sr = PcmFormat.ClampToPcm16((float)r);
            output[i * 2] = sl;
            output[i * 2 + 1] = sr;

            int al = sl < 0 ? -sl : sl;
            int ar = sr < 0 ? -sr : sr;
            if (al > peak) peak = al;
            if (ar > peak) peak = ar;

            _frac += _ratio;
            while (_frac >= 1.0 && _primed)
            {
                _frac -= 1.0;
                _curL = _nextL; _curR = _nextR;
                if (!TryReadFrame(out double nl, out double nr))
                {
                    // 本地与环形缓冲都取空：输出静音并在下一帧尝试重新同步，避免播放过期采样。
                    _primed = false;
                    underruns++;
                }
                else
                {
                    _nextL = nl; _nextR = nr;
                }
            }
        }

        Buffer.BlockCopy(output, 0, buffer, offset, frames * PcmFormat.BytesPerFrame);
        int remainder = count - frames * PcmFormat.BytesPerFrame;
        if (remainder > 0) Array.Clear(buffer, offset + frames * PcmFormat.BytesPerFrame, remainder);

        if (underruns > 0) Interlocked.Add(ref _underrunFrames, underruns);
        if (peak > 0) RaisePeak(peak);
        return count;
    }

    private void UpdateServo(int framesRequested)
    {
        _servoAccumulator += framesRequested;
        if (_servoAccumulator < ServoIntervalFrames) return;
        _servoAccumulator = 0;

        int buffered = BufferedFrames;
        int error = buffered - _targetFrames;
        double desired = 1.0;
        if (Math.Abs(error) > _deadbandFrames)
        {
            double normalized = Math.Clamp(error / (double)_targetFrames, -0.5, 0.5);
            desired = 1.0 + _kp * normalized;
        }

        desired = Math.Clamp(desired, 1.0 - _maxCorrection, 1.0 + _maxCorrection);
        double current = Volatile.Read(ref _ratio);
        double next = current + (desired - current) * _ratioSmoothing;
        Volatile.Write(ref _ratio, next);
        double instantPpm = (1.0 - next) * 1_000_000.0;
        double shown = Volatile.Read(ref _displayCorrectionPpm);
        Volatile.Write(ref _displayCorrectionPpm, shown + (instantPpm - shown) * 0.02);
    }

    private void RefillLocal()
    {
        _localFrames = 0;
        _localRead = 0;
        int n = _ring.Read(_local, LocalCapacityFrames);
        _localFrames = n;
    }

    private bool TryReadFrame(out double l, out double r)
    {
        if (_localRead >= _localFrames)
        {
            RefillLocal();
            if (_localFrames == 0)
            {
                l = 0; r = 0;
                return false;
            }
        }

        int idx = _localRead * 2;
        l = _local[idx];
        r = _local[idx + 1];
        _localRead++;
        return true;
    }

    private void RaisePeak(int value)
    {
        int current = Volatile.Read(ref _peak);
        while (value > current)
        {
            int original = Interlocked.CompareExchange(ref _peak, value, current);
            if (original == current) break;
            current = original;
        }
    }
}
