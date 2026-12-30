using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Devices;
using SpeakerSync.Core.Localization;
using SpeakerSync.Core.Sources;

namespace SpeakerSync.Core.Sync;

/// <summary>
/// 多扬声器同步播放引擎。
///
/// 核心思路：
///   - 主时钟：一个高优先级馈送线程按 Stopwatch（播放期间提升到 1 ms 定时器精度）以 48 kHz
///     向所有设备的环形缓冲写入同一份 PCM 数据；
///   - 每设备独立输出：每个设备一个 WASAPI 共享模式 WasapiOut，由 SinkWaveProvider 从自己的
///     环形缓冲取数，并用自适应重采样伺服抵消设备采样时钟漂移（±4000 ppm）；
///   - 延迟补偿：目标缓冲 = 100 ms + trim，预填充 = 目标缓冲 + WASAPI 启动预取量（约 50 ms），
///     多出的 trim 帧静音使该设备相对其它设备延后 trim 毫秒出声；
///   - 热接入：新设备从历史缓冲取最近 LeadFrames 帧做预填充，从当前可听位置无缝汇合；
///   - 暂停/恢复：暂停时释放所有输出流，恢复时从暂停位置重新预填充并重建输出，
///     避免不同驱动在 Pause/Play 时内部预取行为不一致导致的错位与欠载；
///   - 设备断开：只释放该设备的输出流，其余设备不受影响；若全部断开则冻结主时钟进入
///     “等待扬声器”状态，新设备接入后从冻结位置继续。
/// </summary>
public sealed class SyncEngine : IDisposable
{
    public const int BaseTargetMs = 100;
    public const int WasapiLatencyMs = 50;
    public const int MaxTrimMs = 500;
    public const float MinGainDb = -12f;
    public const float MaxGainDb = 6f;

    private const int SampleRate = PcmFormat.SampleRate;
    private const int BaseTargetFrames = SampleRate * BaseTargetMs / 1000;          // 4800
    private const int WasapiLatencyFrames = SampleRate * WasapiLatencyMs / 1000;   // 2400
    private const int LeadFrames = BaseTargetFrames + WasapiLatencyFrames;          // 7200（150 ms）
    private const int HistoryCapacityFrames = SampleRate * 3;
    private const int RingHeadroomFrames = SampleRate / 2;                          // 500 ms
    private const int MaxChunkFrames = 480;                                         // 10 ms
    private const int EndTailMs = BaseTargetMs + MaxTrimMs + WasapiLatencyMs + 150; // 800 ms
    private const int RetryCooldownMs = 2500;

    private static readonly long RetryCooldownTicks = Stopwatch.Frequency * RetryCooldownMs / 1000;
    private static readonly long EndTailTicks = Stopwatch.Frequency * EndTailMs / 1000;

    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly Dictionary<string, OutputConfig> _desired = new();
    private readonly Dictionary<string, SinkHandle> _sinks = new();
    private readonly Dictionary<string, string> _errors = new();
    private readonly Dictionary<string, long> _retryAfter = new();
    private readonly HashSet<string> _attaching = new();
    private readonly PcmRingBuffer _history = new(HistoryCapacityFrames, overwriteOldest: true);
    private readonly short[] _feedBuffer = new short[MaxChunkFrames * PcmFormat.Channels];

    private IAudioSource? _source;
    private PlaybackState _state = PlaybackState.Stopped;
    private bool _clockRunning;
    private bool _timerActive;
    private int _suppressRetries;
    private long _clockStartTicks;
    private long _fedSinceClockStart;
    private bool _ending;
    private long _endingSinceTicks;
    private long _pausedPositionFrames;
    private long _stoppedPositionFrames;
    private long _playheadOffsetFrames;
    private bool _loop;
    private float _masterVolume = 0.65f;
    private volatile bool _threadExit;
    private bool _disposed;

    public event Action? StateChanged;
    public event Action? PlaybackCompleted;
    public event Action<string>? SourceError;

    public SyncEngine()
    {
        _thread = new Thread(FeederLoop)
        {
            IsBackground = true,
            Name = "SpeakerSync.Feeder",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    // ------------------------------------------------------------------ 公共属性

    public PlaybackState State
    {
        get { lock (_gate) return _state; }
    }

    public bool IsWaitingForDevices
    {
        get { lock (_gate) return _state == PlaybackState.Playing && _sinks.Count == 0; }
    }

    public int ActiveSinkCount
    {
        get { lock (_gate) return _sinks.Count; }
    }

    public bool Loop
    {
        get { lock (_gate) return _loop; }
        set { lock (_gate) _loop = value; }
    }

    /// <summary>主音量线性增益（0..1）。馈送线程写入设备前统一应用。</summary>
    public float MasterVolume
    {
        get => Volatile.Read(ref _masterVolume);
        set => Volatile.Write(ref _masterVolume, Math.Clamp(value, 0f, 1f));
    }

    public long? TotalFrames
    {
        get { lock (_gate) return _source?.TotalFrames; }
    }

    public long PositionFrames
    {
        get
        {
            lock (_gate)
            {
                if (_source == null) return 0;
                if (_state == PlaybackState.Stopped) return _stoppedPositionFrames;
                if (_state == PlaybackState.Paused) return _pausedPositionFrames;
                return ComputePlayheadLocked();
            }
        }
    }

    public bool CanSeek
    {
        get { lock (_gate) return _source?.CanSeek == true; }
    }

    public bool IsLiveSource
    {
        get { lock (_gate) return _source?.IsLive == true; }
    }

    // ------------------------------------------------------------------ 音源与传输控制

    public void SetSource(IAudioSource? source)
    {
        lock (_gate)
        {
            if (_state != PlaybackState.Stopped)
                throw new InvalidOperationException(Loc.ErrStopBeforeSwitchSource);
            _source = source;
            _stoppedPositionFrames = 0;
            _pausedPositionFrames = 0;
            _playheadOffsetFrames = 0;
            _ending = false;
            _endingSinceTicks = 0;
            _errors.Clear();
            _retryAfter.Clear();
        }
    }

    public void Play()
    {
        List<OutputConfig> configs;
        IAudioSource? source;
        lock (_gate)
        {
            if (_state != PlaybackState.Stopped) return;
            if (_source == null) throw new InvalidOperationException(Loc.ErrNoSource);
            _state = PlaybackState.Playing;
            _suppressRetries++;
            _ending = false;
            _endingSinceTicks = 0;
            _errors.Clear();
            _retryAfter.Clear();
            _sinks.Clear();
            _history.Clear();
            StopClockLocked();
            _playheadOffsetFrames = 0;
            _pausedPositionFrames = 0;
            source = _source;
            configs = _desired.Values.ToList();
        }

        RaiseStateChanged();
        List<SinkHandle>? opened = null;
        try
        {
            try
            {
                source.Start();
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (_state == PlaybackState.Playing) _state = PlaybackState.Stopped;
                }
                RaiseSourceError(Loc.ErrStartSource(ex.Message));
                return;
            }

            opened = OpenSinksForConfigs(configs);
            bool aborted = false;
            Exception? prefillError = null;

            lock (_gate)
            {
                if (_state != PlaybackState.Playing)
                {
                    aborted = true;
                }
                else if (opened.Count > 0)
                {
                    try
                    {
                        var prefill = new short[LeadFrames * PcmFormat.Channels];
                        bool eos = ReadPrefillLocked(prefill, LeadFrames);
                        _history.Clear();
                        _history.Write(prefill, LeadFrames);
                        foreach (SinkHandle sink in opened)
                        {
                            sink.Ring.Write(prefill, LeadFrames);
                            WriteTrimSilence(sink);
                            _sinks[sink.Config.DeviceId] = sink;
                        }
                        _ending = eos;
                        _endingSinceTicks = 0;
                        _playheadOffsetFrames = LeadFrames;
                    }
                    catch (Exception ex)
                    {
                        prefillError = ex;
                        _sinks.Clear();
                        _history.Clear();
                        _ending = false;
                        _playheadOffsetFrames = 0;
                    }
                }
                else
                {
                    _history.Clear();
                    _playheadOffsetFrames = 0;
                }
            }

            if (aborted)
            {
                DisposeSinks(opened);
                return;
            }

            if (prefillError != null)
            {
                DisposeSinks(opened);
                FinishPlayback(completed: false, error: Loc.ErrReadSource(prefillError.Message));
                return;
            }

            if (opened.Count > 0) StartSinks(opened);
        }
        catch (Exception ex)
        {
            HashSet<SinkHandle> attached;
            lock (_gate) attached = _sinks.Values.ToHashSet();
            if (opened != null)
                DisposeSinks(opened.Where(s => !attached.Contains(s)).ToList());
            FinishPlayback(completed: false, error: Loc.ErrPlayStartFailed(ex.Message));
        }
        finally
        {
            lock (_gate) _suppressRetries--;
            _wake.Set();
            RaiseStateChanged();
        }
    }

    public void Pause()
    {
        List<SinkHandle> toDispose;
        IAudioSource? source;
        lock (_gate)
        {
            if (_state != PlaybackState.Playing) return;
            _pausedPositionFrames = ComputePlayheadLocked();
            _state = PlaybackState.Paused;
            StopClockLocked();
            toDispose = _sinks.Values.ToList();
            _sinks.Clear();
            _history.Clear();
            _ending = false;
            _endingSinceTicks = 0;
            _playheadOffsetFrames = 0;
            _errors.Clear();
            _retryAfter.Clear();
            source = _source;
        }

        DisposeSinks(toDispose);
        try { source?.Pause(); } catch { }
        RaiseStateChanged();
    }

    public void Resume()
    {
        IAudioSource? source;
        long resumeFrame;
        lock (_gate)
        {
            if (_state != PlaybackState.Paused) return;
            _state = PlaybackState.Playing;
            _suppressRetries++;
            _errors.Clear();
            _retryAfter.Clear();
            _history.Clear();
            _ending = false;
            _endingSinceTicks = 0;
            _playheadOffsetFrames = 0;
            source = _source;
            resumeFrame = _pausedPositionFrames;
        }

        try
        {
            source?.Resume();
            if (source != null && source.CanSeek) source.Seek(resumeFrame);
            RebuildPlayingSinks();
        }
        catch (Exception ex)
        {
            FinishPlayback(completed: false, error: Loc.ErrResumeFailed(ex.Message));
        }
        finally
        {
            lock (_gate) _suppressRetries--;
            _wake.Set();
            RaiseStateChanged();
        }
    }

    public void Stop()
    {
        List<SinkHandle> toDispose;
        IAudioSource? source;
        lock (_gate)
        {
            if (_state == PlaybackState.Stopped) return;
            _state = PlaybackState.Stopped;
            StopClockLocked();
            toDispose = _sinks.Values.ToList();
            _sinks.Clear();
            _history.Clear();
            _ending = false;
            _endingSinceTicks = 0;
            _pausedPositionFrames = 0;
            _stoppedPositionFrames = 0;
            _playheadOffsetFrames = 0;
            _errors.Clear();
            _retryAfter.Clear();
            source = _source;
        }

        DisposeSinks(toDispose);
        try { source?.Stop(); } catch { }
        RaiseStateChanged();
    }

    /// <summary>定位到指定帧（48 kHz 帧号）。播放中定位会重建所有输出流，可能有短暂断续。</summary>
    public void Seek(long frame)
    {
        List<SinkHandle>? old = null;
        Exception? seekError = null;
        bool rebuild = false;
        bool wasPlaying = false;

        lock (_gate)
        {
            IAudioSource? source = _source;
            if (source == null || !source.CanSeek) return;
            long? total = source.TotalFrames;
            frame = total.HasValue && total.Value > 0
                ? Math.Clamp(frame, 0, total.Value)
                : Math.Max(0, frame);

            if (_state == PlaybackState.Stopped)
            {
                try
                {
                    source.Seek(frame);
                    _stoppedPositionFrames = frame;
                    _playheadOffsetFrames = 0;
                }
                catch (Exception ex) { seekError = ex; }
            }
            else if (_state == PlaybackState.Paused)
            {
                try
                {
                    source.Seek(frame);
                    _pausedPositionFrames = frame;
                }
                catch (Exception ex) { seekError = ex; }
            }
            else
            {
                wasPlaying = true;
                old = _sinks.Values.ToList();
                _sinks.Clear();
                StopClockLocked();
                _history.Clear();
                _ending = false;
                _endingSinceTicks = 0;
                _playheadOffsetFrames = 0;
                _errors.Clear();
                _retryAfter.Clear();
                try
                {
                    source.Seek(frame);
                    rebuild = true;
                }
                catch (Exception ex)
                {
                    seekError = ex;
                    _state = PlaybackState.Stopped;
                    _stoppedPositionFrames = 0;
                }
            }
        }

        if (seekError != null)
        {
            if (old != null)
            {
                DisposeSinks(old);
                try { _source?.Stop(); } catch { }
            }
            RaiseSourceError(Loc.ErrSeekFailed(seekError.Message));
            RaiseStateChanged();
            return;
        }

        if (!rebuild || !wasPlaying) return;

        DisposeSinks(old!);
        lock (_gate) _suppressRetries++;
        try
        {
            RebuildPlayingSinks();
        }
        catch (Exception ex)
        {
            FinishPlayback(completed: false, error: Loc.ErrRebuildAfterSeek(ex.Message));
        }
        finally
        {
            lock (_gate) _suppressRetries--;
            _wake.Set();
            RaiseStateChanged();
        }
    }

    // ------------------------------------------------------------------ 输出设备管理

    public void AddOutput(DeviceInfo device, int trimMs, float gainDb, OutputChannelMode channel = OutputChannelMode.Stereo)
        => SetOutput(device.Id, device.Name, trimMs, gainDb, channel);

    public void UpdateOutput(string deviceId, int trimMs, float gainDb, OutputChannelMode channel = OutputChannelMode.Stereo)
        => SetOutput(deviceId, null, trimMs, gainDb, channel);

    public void RemoveOutput(string deviceId)
    {
        SinkHandle? sink = null;
        bool finishEnding = false;
        lock (_gate)
        {
            _desired.Remove(deviceId);
            _errors.Remove(deviceId);
            _retryAfter.Remove(deviceId);
            if (_sinks.TryGetValue(deviceId, out sink))
            {
                _sinks.Remove(deviceId);
                if (_state == PlaybackState.Playing && _sinks.Count == 0)
                {
                    if (_ending) finishEnding = true;
                    else EnterWaitingLocked();
                }
            }
        }
        if (sink != null) DisposeSinkOutside(sink);
        if (finishEnding) FinishPlayback(completed: true, error: null);
    }

    public IReadOnlyList<OutputSnapshot> GetOutputSnapshots()
    {
        lock (_gate)
        {
            var list = new List<OutputSnapshot>(_desired.Count);
            foreach (KeyValuePair<string, OutputConfig> kv in _desired)
            {
                OutputConfig cfg = kv.Value;
                if (_sinks.TryGetValue(kv.Key, out SinkHandle? sink))
                {
                    int peak = sink.Provider.ConsumePeak();
                    list.Add(new OutputSnapshot(
                        kv.Key, true, OutputHealth.Playing,
                        sink.Provider.BufferedFrames * 1000.0 / SampleRate,
                        sink.Provider.DisplayCorrectionPpm,
                        sink.Provider.UnderrunFrames,
                        peak, null, cfg.TrimMs, cfg.GainDb, cfg.Channel));
                    continue;
                }

                string? err = _errors.GetValueOrDefault(kv.Key);
                OutputHealth health;
                if (_state == PlaybackState.Stopped) health = OutputHealth.Idle;
                else if (_state == PlaybackState.Paused) health = OutputHealth.Paused;
                else health = err != null ? OutputHealth.Error : OutputHealth.Connecting;
                list.Add(new OutputSnapshot(kv.Key, false, health, 0, 0, 0, 0, err, cfg.TrimMs, cfg.GainDb, cfg.Channel));
            }
            return list;
        }
    }

    private void SetOutput(string deviceId, string? name, int trimMs, float gainDb, OutputChannelMode channel)
    {
        trimMs = Math.Clamp(trimMs, 0, MaxTrimMs);
        gainDb = Math.Clamp(gainDb, MinGainDb, MaxGainDb);
        if (!Enum.IsDefined(channel)) channel = OutputChannelMode.Stereo;
        SinkHandle? detach = null;
        bool attach = false;

        lock (_gate)
        {
            OutputConfig cfg;
            if (_desired.TryGetValue(deviceId, out OutputConfig? existing))
                cfg = existing with { DeviceName = name ?? existing.DeviceName, TrimMs = trimMs, GainDb = gainDb, Channel = channel };
            else
                cfg = new OutputConfig(deviceId, name ?? Loc.DefaultDeviceConfigName, trimMs, gainDb, channel);

            _desired[deviceId] = cfg;
            _errors.Remove(deviceId);
            _retryAfter.Remove(deviceId);

            // 停止或暂停状态下只记录选择，播放/恢复时会统一重建输出流。
            if (_state != PlaybackState.Playing) return;

            if (_sinks.TryGetValue(deviceId, out SinkHandle? sink))
            {
                if (sink.Config.TrimMs != trimMs)
                {
                    _sinks.Remove(deviceId);
                    detach = sink;
                    if (_attaching.Add(deviceId)) attach = true;
                    if (_sinks.Count == 0)
                    {
                        if (_ending)
                        {
                            _ending = false;
                            _endingSinceTicks = 0;
                        }
                        EnterWaitingLocked();
                    }
                }
                else
                {
                    sink.Config = cfg;
                    sink.Provider.Gain = GainDbToLinear(gainDb);
                    sink.Provider.Channel = channel;
                }
            }
            else if (!_attaching.Contains(deviceId))
            {
                if (_attaching.Add(deviceId)) attach = true;
            }
        }

        if (detach != null) DisposeSinkOutside(detach);
        if (attach) TryAttachOutput(deviceId, alreadyMarked: true);
    }

    private bool TryAttachOutput(string deviceId, bool alreadyMarked = false)
    {
        OutputConfig? cfg;
        lock (_gate)
        {
            if (_state != PlaybackState.Playing ||
                !_desired.TryGetValue(deviceId, out cfg) ||
                _sinks.ContainsKey(deviceId))
            {
                if (alreadyMarked) _attaching.Remove(deviceId);
                return false;
            }
            if (!alreadyMarked)
            {
                if (!_attaching.Add(deviceId)) return false;
            }
        }

        SinkHandle? opened = null;
        try
        {
            opened = OpenSink(cfg, out string? openError);
            if (opened == null)
            {
                RecordFailure(deviceId, openError ?? Loc.ErrCannotOpenOutput);
                return false;
            }

            bool playNow;
            bool startClock = false;

            lock (_gate)
            {
                if (_state != PlaybackState.Playing ||
                    !_desired.TryGetValue(deviceId, out OutputConfig? latestCfg) ||
                    _sinks.ContainsKey(deviceId))
                {
                    return false;
                }

                if (latestCfg.TrimMs != opened.Config.TrimMs)
                {
                    _retryAfter[deviceId] = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 10;
                    return false;
                }

                opened.Config = latestCfg;
                opened.Provider.Gain = GainDbToLinear(latestCfg.GainDb);
                opened.Provider.Channel = latestCfg.Channel;
                var prefill = new short[LeadFrames * PcmFormat.Channels];

                if (_sinks.Count == 0 || !_clockRunning)
                {
                    // 等待状态下第一个接入的设备：从当前音源位置读取预填充，然后启动主时钟
                    bool eos = ReadPrefillLocked(prefill, LeadFrames);
                    _history.Clear();
                    _history.Write(prefill, LeadFrames);
                    opened.Ring.Write(prefill, LeadFrames);
                    WriteTrimSilence(opened);
                    _sinks[deviceId] = opened;
                    _errors.Remove(deviceId);
                    _ending = eos;
                    _endingSinceTicks = 0;
                    _playheadOffsetFrames = LeadFrames;
                    playNow = true;
                    startClock = true;
                }
                else
                {
                    // 播放中热接入：取历史缓冲中最近 LeadFrames 帧，从当前可听位置汇合
                    if (!_history.CopyLatest(prefill, LeadFrames))
                        Array.Clear(prefill, 0, prefill.Length);
                    opened.Ring.Write(prefill, LeadFrames);
                    WriteTrimSilence(opened);
                    _sinks[deviceId] = opened;
                    _errors.Remove(deviceId);
                    playNow = true;
                }
            }

            if (playNow)
            {
                try
                {
                    opened.Output.Play();
                    opened.Started = true;
                }
                catch (Exception ex)
                {
                    RemoveSinkIfCurrent(deviceId, opened);
                    RecordFailure(deviceId, Loc.ErrStartOutput(DescribeError(ex)));
                    return false;
                }
            }

            if (startClock)
            {
                bool started = false;
                lock (_gate)
                {
                    if (_state == PlaybackState.Playing &&
                        _sinks.TryGetValue(deviceId, out SinkHandle? cur) &&
                        ReferenceEquals(cur, opened))
                    {
                        StartClockLocked();
                        if (_ending) _endingSinceTicks = _clockStartTicks;
                        started = true;
                    }
                }
                if (!started)
                {
                    RemoveSinkIfCurrent(deviceId, opened);
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            RemoveSinkIfCurrent(deviceId, opened);
            RecordFailure(deviceId, DescribeError(ex));
            return false;
        }
        finally
        {
            bool disposeOpened;
            lock (_gate)
            {
                _attaching.Remove(deviceId);
                disposeOpened = opened != null &&
                    !(_sinks.TryGetValue(deviceId, out SinkHandle? cur) && ReferenceEquals(cur, opened));
            }
            if (disposeOpened) DisposeSinkOutside(opened!);
        }
    }

    // ------------------------------------------------------------------ 重建输出（Seek / 恢复）

    /// <summary>调用方需保证 _state == Playing、无现存输出、_suppressRetries 已递增。</summary>
    private void RebuildPlayingSinks()
    {
        List<OutputConfig> configs;
        lock (_gate)
        {
            if (_state != PlaybackState.Playing) return;
            configs = _desired.Values.ToList();
            _sinks.Clear();
            StopClockLocked();
            _history.Clear();
            _playheadOffsetFrames = 0;
        }

        List<SinkHandle> opened = OpenSinksForConfigs(configs);
        bool aborted = false;
        Exception? prefillError = null;

        lock (_gate)
        {
            if (_state != PlaybackState.Playing)
            {
                aborted = true;
            }
            else if (opened.Count > 0)
            {
                try
                {
                    var prefill = new short[LeadFrames * PcmFormat.Channels];
                    bool eos = ReadPrefillLocked(prefill, LeadFrames);
                    _history.Clear();
                    _history.Write(prefill, LeadFrames);
                    foreach (SinkHandle sink in opened)
                    {
                        sink.Ring.Write(prefill, LeadFrames);
                        WriteTrimSilence(sink);
                        _sinks[sink.Config.DeviceId] = sink;
                    }
                    _ending = eos;
                    _endingSinceTicks = 0;
                    _playheadOffsetFrames = LeadFrames;
                }
                catch (Exception ex)
                {
                    prefillError = ex;
                    _sinks.Clear();
                    _history.Clear();
                    _ending = false;
                    _playheadOffsetFrames = 0;
                }
            }
            else
            {
                _history.Clear();
                _ending = false;
                _endingSinceTicks = 0;
                _playheadOffsetFrames = 0;
            }
        }

        if (aborted)
        {
            DisposeSinks(opened);
            return;
        }

        if (prefillError != null)
        {
            DisposeSinks(opened);
            FinishPlayback(completed: false, error: Loc.ErrReadSource(prefillError.Message));
            return;
        }

        if (opened.Count > 0) StartSinks(opened);
    }

    /// <summary>启动已预填充好的输出流；全部失败时回到等待状态。</summary>
    private void StartSinks(List<SinkHandle> sinks)
    {
        foreach (SinkHandle sink in sinks)
        {
            try
            {
                sink.Output.Play();
                sink.Started = true;
            }
            catch (Exception ex)
            {
                RemoveSinkIfCurrent(sink.Config.DeviceId, sink);
                RecordFailure(sink.Config.DeviceId, Loc.ErrStartOutput(DescribeError(ex)));
                DisposeSinkOutside(sink);
            }
        }

        lock (_gate)
        {
            if (_state == PlaybackState.Playing && _sinks.Count > 0)
            {
                StartClockLocked();
                if (_ending) _endingSinceTicks = _clockStartTicks;
            }
            else if (_state == PlaybackState.Playing)
            {
                _history.Clear();
                _ending = false;
                _endingSinceTicks = 0;
                _playheadOffsetFrames = 0;
            }
        }
    }

    private List<SinkHandle> OpenSinksForConfigs(List<OutputConfig> configs)
    {
        var opened = new List<SinkHandle>();
        foreach (OutputConfig cfg in configs)
        {
            lock (_gate)
            {
                if (_state != PlaybackState.Playing || !_desired.ContainsKey(cfg.DeviceId)) continue;
                if (!_attaching.Add(cfg.DeviceId)) continue;
            }

            try
            {
                SinkHandle? sink = OpenSink(cfg, out string? err);
                if (sink != null)
                {
                    opened.Add(sink);
                }
                else
                {
                    lock (_gate)
                    {
                        _errors[cfg.DeviceId] = err ?? Loc.ErrCannotOpenOutput;
                        _retryAfter[cfg.DeviceId] = Stopwatch.GetTimestamp() + RetryCooldownTicks;
                    }
                }
            }
            finally
            {
                lock (_gate) _attaching.Remove(cfg.DeviceId);
            }
        }
        return opened;
    }

    // ------------------------------------------------------------------ 馈送线程

    private void FeederLoop()
    {
        while (true)
        {
            bool didWork = false;
            bool finishEnd = false;
            string? feedError = null;
            List<string>? retries = null;
            int waitMs = 15;

            lock (_gate)
            {
                if (_threadExit) break;

                if (_state == PlaybackState.Playing)
                {
                    waitMs = 2;
                    if (_sinks.Count > 0 && _clockRunning)
                    {
                        try
                        {
                            FeedTickLocked(out finishEnd, out didWork);
                        }
                        catch (Exception ex)
                        {
                            feedError = ex.Message;
                            finishEnd = true;
                        }
                    }
                    else if (_ending && _sinks.Count == 0)
                    {
                        finishEnd = true;
                    }
                }

                if (!finishEnd && _state == PlaybackState.Playing)
                    retries = CollectRetriesLocked();
            }

            if (finishEnd)
            {
                FinishPlayback(completed: feedError == null,
                    error: feedError == null ? null : Loc.ErrPlaybackInterrupted(feedError));
                continue;
            }

            if (retries != null)
            {
                foreach (string id in retries)
                {
                    string deviceId = id;
                    Task.Run(() => TryAttachOutput(deviceId));
                }
            }

            if (!didWork) _wake.WaitOne(waitMs);
        }
    }

    private void FeedTickLocked(out bool finish, out bool didWork)
    {
        finish = false;
        didWork = false;

        long now = Stopwatch.GetTimestamp();
        long elapsedTicks = now - _clockStartTicks;
        if (elapsedTicks < 0) return;

        long targetFed = (long)(elapsedTicks * (double)SampleRate / Stopwatch.Frequency);
        long toFeed = targetFed - _fedSinceClockStart;
        if (toFeed <= 0)
        {
            CheckEndingLocked(now, ref finish);
            return;
        }

        if (toFeed > SampleRate * 2)
        {
            // 系统休眠或长时间卡顿后重新对齐主时钟，避免一次灌入大量数据。
            _clockStartTicks = now;
            _fedSinceClockStart = 0;
            return;
        }

        if (_ending && _endingSinceTicks == 0) _endingSinceTicks = now;
        int chunk = (int)Math.Min(toFeed, MaxChunkFrames);

        if (_ending)
        {
            Array.Clear(_feedBuffer, 0, chunk * PcmFormat.Channels);
            if (_endingSinceTicks != 0 && now - _endingSinceTicks >= EndTailTicks)
            {
                finish = true;
                return;
            }
        }
        else
        {
            int got = ReadSourceFramesLocked(chunk, _feedBuffer);
            if (got < chunk)
            {
                _ending = true;
                _endingSinceTicks = now;
                Array.Clear(_feedBuffer, got * PcmFormat.Channels, (chunk - got) * PcmFormat.Channels);
            }
        }

        ApplyMasterVolume(_feedBuffer, chunk);
        foreach (SinkHandle sink in _sinks.Values)
            sink.Ring.Write(_feedBuffer, chunk);
        _history.Write(_feedBuffer, chunk);
        _fedSinceClockStart += chunk;
        didWork = true;

        CheckEndingLocked(now, ref finish);
    }

    private void CheckEndingLocked(long now, ref bool finish)
    {
        if (_ending && _endingSinceTicks != 0 && now - _endingSinceTicks >= EndTailTicks)
            finish = true;
    }

    private int ReadSourceFramesLocked(int want, short[] buffer)
    {
        int got = 0;
        int guard = 0;
        while (got < want)
        {
            int n = _source!.Read(buffer, got * PcmFormat.Channels, want - got);
            if (n > 0)
            {
                got += n;
                continue;
            }
            if (_loop && _source.CanSeek && (_source.TotalFrames ?? 0) > 0 && guard++ < 8)
            {
                _source.Seek(0);
                continue;
            }
            break;
        }
        return got;
    }

    /// <summary>读取预填充帧并补零；返回 true 表示途中到达音源末尾。</summary>
    private bool ReadPrefillLocked(short[] buffer, int frames)
    {
        int got = 0;
        int guard = 0;
        while (got < frames)
        {
            int n = _source!.Read(buffer, got * PcmFormat.Channels, frames - got);
            if (n > 0)
            {
                got += n;
                continue;
            }
            if (_loop && _source.CanSeek && (_source.TotalFrames ?? 0) > 0 && guard++ < 16)
            {
                _source.Seek(0);
                continue;
            }
            break;
        }
        if (got < frames)
            Array.Clear(buffer, got * PcmFormat.Channels, (frames - got) * PcmFormat.Channels);
        return got < frames;
    }

    private void ApplyMasterVolume(short[] buffer, int frames)
    {
        float gain = Volatile.Read(ref _masterVolume);
        if (gain >= 0.999f) return;
        int samples = frames * PcmFormat.Channels;
        for (int i = 0; i < samples; i++)
            buffer[i] = PcmFormat.ClampToPcm16(buffer[i] * gain);
    }

    private List<string>? CollectRetriesLocked()
    {
        if (_suppressRetries > 0 || _desired.Count == 0) return null;
        List<string>? list = null;
        long now = Stopwatch.GetTimestamp();
        foreach (string id in _desired.Keys)
        {
            if (_sinks.ContainsKey(id) || _attaching.Contains(id)) continue;
            if (_retryAfter.TryGetValue(id, out long due) && now < due) continue;
            _retryAfter[id] = now + RetryCooldownTicks;
            (list ??= new List<string>()).Add(id);
        }
        return list;
    }

    private void StartClockLocked()
    {
        _clockStartTicks = Stopwatch.GetTimestamp();
        _fedSinceClockStart = 0;
        _clockRunning = true;
        if (!_timerActive) _timerActive = NativeTiming.TryBegin();
        _wake.Set();
    }

    private void StopClockLocked()
    {
        _clockRunning = false;
        if (_timerActive)
        {
            NativeTiming.End();
            _timerActive = false;
        }
    }

    /// <summary>最后一个输出断开时进入等待：冻结主时钟，并把可定位音源回退到当前可听位置。</summary>
    private void EnterWaitingLocked()
    {
        StopClockLocked();
        _history.Clear();
        long heard = ComputePlayheadLocked();
        _playheadOffsetFrames = 0;
        if (_source != null && _source.CanSeek)
        {
            try { _source.Seek(heard); } catch { /* 回退失败时允许位置有最多 150 ms 的跳跃 */ }
        }
    }

    private long ComputePlayheadLocked()
    {
        if (_source == null) return 0;
        long? totalOpt = _source.TotalFrames;
        long pos = _source.PositionFrames - _playheadOffsetFrames;
        if (totalOpt.HasValue && totalOpt.Value > 0)
        {
            long total = totalOpt.Value;
            if (_ending && !_loop) return total;
            if (_loop && _source.CanSeek)
            {
                pos %= total;
                if (pos < 0) pos += total;
            }
            else
            {
                pos = Math.Clamp(pos, 0, total);
            }
        }
        else if (pos < 0)
        {
            pos = 0;
        }
        return pos;
    }

    // ------------------------------------------------------------------ 结束流程

    private void FinishPlayback(bool completed, string? error)
    {
        List<SinkHandle> toDispose;
        IAudioSource? source;
        lock (_gate)
        {
            if (_state == PlaybackState.Stopped) return;
            toDispose = _sinks.Values.ToList();
            _sinks.Clear();
            _history.Clear();
            StopClockLocked();
            _state = PlaybackState.Stopped;
            _ending = false;
            _endingSinceTicks = 0;
            _pausedPositionFrames = 0;
            _stoppedPositionFrames = 0;
            _playheadOffsetFrames = 0;
            _errors.Clear();
            _retryAfter.Clear();
            source = _source;
        }

        DisposeSinks(toDispose);
        try { source?.Stop(); } catch { }

        RaiseStateChanged();
        if (error != null) RaiseSourceError(error);
        else if (completed) PlaybackCompleted?.Invoke();
    }

    private void RecordFailure(string deviceId, string error)
    {
        lock (_gate)
        {
            _errors[deviceId] = error;
            _retryAfter[deviceId] = Stopwatch.GetTimestamp() + RetryCooldownTicks;
        }
    }

    private void RemoveSinkIfCurrent(string deviceId, SinkHandle? sink)
    {
        if (sink == null) return;
        lock (_gate)
        {
            if (_sinks.TryGetValue(deviceId, out SinkHandle? cur) && ReferenceEquals(cur, sink))
            {
                _sinks.Remove(deviceId);
                if (_state == PlaybackState.Playing && _sinks.Count == 0 && !_ending)
                    EnterWaitingLocked();
            }
        }
    }

    // ------------------------------------------------------------------ 输出流创建与释放

    private SinkHandle? OpenSink(OutputConfig cfg, out string? error)
    {
        MMDevice? device = null;
        WasapiOut? output = null;
        try
        {
            using (var enumerator = new MMDeviceEnumerator())
            {
                device = enumerator.GetDevice(cfg.DeviceId);
            }
            if (device.State != DeviceState.Active)
                throw new InvalidOperationException(Loc.ErrDeviceUnavailable);

            int trimFrames = TrimToFrames(cfg.TrimMs);
            int targetFrames = BaseTargetFrames + trimFrames;
            var ring = new PcmRingBuffer(targetFrames + RingHeadroomFrames);
            var provider = new SinkWaveProvider(ring, targetFrames, GainDbToLinear(cfg.GainDb))
            {
                Channel = cfg.Channel,
            };
            output = new WasapiOut(device, AudioClientShareMode.Shared, true, WasapiLatencyMs);
            output.Init(provider);

            error = null;
            return new SinkHandle
            {
                Config = cfg,
                Device = device,
                Output = output,
                Ring = ring,
                Provider = provider,
            };
        }
        catch (Exception ex)
        {
            try { output?.Dispose(); } catch { }
            try { device?.Dispose(); } catch { }
            error = DescribeError(ex);
            return null;
        }
    }

    private void WriteTrimSilence(SinkHandle sink)
    {
        int trimFrames = TrimToFrames(sink.Config.TrimMs);
        if (trimFrames > 0) WriteSilence(sink, trimFrames);
    }

    private static void WriteSilence(SinkHandle sink, int frames)
    {
        const int chunk = 2048;
        var zeros = new short[chunk * PcmFormat.Channels];
        int remaining = frames;
        while (remaining > 0)
        {
            int n = Math.Min(remaining, chunk);
            sink.Ring.Write(zeros, n);
            remaining -= n;
        }
    }

    private static void DisposeSinks(IEnumerable<SinkHandle> sinks)
    {
        foreach (SinkHandle sink in sinks) DisposeSinkOutside(sink);
    }

    private static void DisposeSinkOutside(SinkHandle sink)
    {
        try { sink.Output.Stop(); } catch { }
        try { sink.Output.Dispose(); } catch { }
        try { sink.Device.Dispose(); } catch { }
    }

    private static int TrimToFrames(int trimMs)
        => (int)Math.Round(SampleRate * Math.Clamp(trimMs, 0, MaxTrimMs) / 1000.0);

    private static float GainDbToLinear(float gainDb)
        => (float)Math.Pow(10.0, Math.Clamp(gainDb, MinGainDb, MaxGainDb) / 20.0);

    private static string DescribeError(Exception ex)
    {
        string msg = ex.Message.Replace("\r", " ").Replace("\n", " ").Trim();
        if (msg.Length > 110) msg = msg[..110] + "…";
        return msg.Length > 0 ? msg : ex.GetType().Name;
    }

    private void RaiseStateChanged() => StateChanged?.Invoke();
    private void RaiseSourceError(string message) => SourceError?.Invoke(message);

    // ------------------------------------------------------------------ 释放

    public void Dispose()
    {
        List<SinkHandle> sinks;
        IAudioSource? source;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _threadExit = true;
            _state = PlaybackState.Stopped;
            StopClockLocked();
            sinks = _sinks.Values.ToList();
            _sinks.Clear();
            _history.Clear();
            _ending = false;
            source = _source;
        }
        _wake.Set();
        try
        {
            if (Thread.CurrentThread != _thread) _thread.Join(1500);
        }
        catch { }
        DisposeSinks(sinks);
        try { source?.Stop(); } catch { }
        try { _wake.Dispose(); } catch { }
    }

    private sealed class SinkHandle
    {
        public required OutputConfig Config { get; set; }
        public required MMDevice Device { get; init; }
        public required WasapiOut Output { get; init; }
        public required PcmRingBuffer Ring { get; init; }
        public required SinkWaveProvider Provider { get; init; }
        public bool Started { get; set; }
    }
}
