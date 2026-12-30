namespace SpeakerSync.Core.Audio;

/// <summary>
/// 线程安全的交错立体声 PCM16 环形缓冲区（以“帧”为计数单位，一帧 = 左右两个 short）。
/// 默认写满时丢弃新写入的帧（用于设备输出缓冲）；开启 overwriteOldest 时覆盖最旧帧（用于历史缓冲）。
/// </summary>
public sealed class PcmRingBuffer
{
    private readonly object _sync = new();
    private readonly short[] _buffer;
    private readonly bool _overwriteOldest;
    private int _head;   // 读指针（帧）
    private int _count;  // 当前帧数
    private long _droppedFrames;

    public PcmRingBuffer(int capacityFrames, bool overwriteOldest = false)
    {
        if (capacityFrames <= 0) throw new ArgumentOutOfRangeException(nameof(capacityFrames));
        CapacityFrames = capacityFrames;
        _buffer = new short[capacityFrames * PcmFormat.Channels];
        _overwriteOldest = overwriteOldest;
    }

    public int CapacityFrames { get; }

    public int CountFrames
    {
        get { lock (_sync) return _count; }
    }

    public int FreeFrames
    {
        get { lock (_sync) return CapacityFrames - _count; }
    }

    public long DroppedFrames
    {
        get { lock (_sync) return _droppedFrames; }
    }

    /// <summary>写入若干帧，返回实际写入的帧数。</summary>
    public int Write(ReadOnlySpan<short> data, int frames)
    {
        if (frames <= 0) return 0;
        if (data.Length < frames * PcmFormat.Channels)
            throw new ArgumentException(Localization.Loc.ErrDataTooShort, nameof(data));

        lock (_sync)
        {
            if (frames > CapacityFrames)
            {
                if (_overwriteOldest)
                {
                    // 覆盖模式：只保留最后 CapacityFrames 帧。
                    int skip = frames - CapacityFrames;
                    data = data.Slice(skip * PcmFormat.Channels);
                    _droppedFrames += skip;
                    frames = CapacityFrames;
                    _head = 0;
                    _count = 0;
                }
                else
                {
                    // 丢弃模式：保留最先写入的 CapacityFrames 帧，其余丢弃。
                    _droppedFrames += frames - CapacityFrames;
                    frames = CapacityFrames;
                }
            }

            int free = CapacityFrames - _count;
            int toWrite = frames;
            if (toWrite > free)
            {
                if (_overwriteOldest)
                {
                    int overflow = toWrite - free;
                    _head = (_head + overflow) % CapacityFrames;
                    _count -= overflow;
                    _droppedFrames += overflow;
                }
                else
                {
                    _droppedFrames += toWrite - free;
                    toWrite = free;
                }
            }

            if (toWrite <= 0) return 0;

            int tail = (_head + _count) % CapacityFrames;
            int first = Math.Min(toWrite, CapacityFrames - tail);
            data.Slice(0, first * PcmFormat.Channels)
                .CopyTo(_buffer.AsSpan(tail * PcmFormat.Channels, first * PcmFormat.Channels));
            int second = toWrite - first;
            if (second > 0)
            {
                data.Slice(first * PcmFormat.Channels, second * PcmFormat.Channels)
                    .CopyTo(_buffer.AsSpan(0, second * PcmFormat.Channels));
            }

            _count += toWrite;
            return toWrite;
        }
    }

    /// <summary>读取若干帧，返回实际读取的帧数。</summary>
    public int Read(Span<short> destination, int frames)
    {
        if (frames <= 0) return 0;
        if (destination.Length < frames * PcmFormat.Channels)
            throw new ArgumentException(Localization.Loc.ErrDestinationTooSmall, nameof(destination));

        lock (_sync)
        {
            int toRead = Math.Min(frames, _count);
            if (toRead <= 0) return 0;

            int first = Math.Min(toRead, CapacityFrames - _head);
            _buffer.AsSpan(_head * PcmFormat.Channels, first * PcmFormat.Channels)
                .CopyTo(destination);
            int second = toRead - first;
            if (second > 0)
            {
                _buffer.AsSpan(0, second * PcmFormat.Channels)
                    .CopyTo(destination.Slice(first * PcmFormat.Channels));
            }

            _head = (_head + toRead) % CapacityFrames;
            _count -= toRead;
            return toRead;
        }
    }

    /// <summary>复制最近 frames 帧但不消费；数据不足时返回 false。</summary>
    public bool CopyLatest(Span<short> destination, int frames)
    {
        if (frames < 0) return false;
        if (frames == 0) return true;
        if (destination.Length < frames * PcmFormat.Channels) return false;

        lock (_sync)
        {
            if (_count < frames) return false;
            int start = (_head + _count - frames) % CapacityFrames;
            int first = Math.Min(frames, CapacityFrames - start);
            _buffer.AsSpan(start * PcmFormat.Channels, first * PcmFormat.Channels).CopyTo(destination);
            int second = frames - first;
            if (second > 0)
            {
                _buffer.AsSpan(0, second * PcmFormat.Channels)
                    .CopyTo(destination.Slice(first * PcmFormat.Channels));
            }
            return true;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _head = 0;
            _count = 0;
        }
    }
}
