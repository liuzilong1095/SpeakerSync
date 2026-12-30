using System.Globalization;

namespace SpeakerSync.Core.Localization;

public enum AppLanguage
{
    Chinese = 0,
    English = 1,
}

/// <summary>
/// 应用内所有界面文案的中英双语资源与运行时语言切换。
/// 控件在每次绘制时读取 <see cref="Loc"/> 的当前值，切换语言后重绘即可立即生效，无需重启。
/// </summary>
public static class Loc
{
    private static AppLanguage _current = DetectSystemLanguage();

    public static AppLanguage Current => _current;

    public static bool IsEnglish => _current == AppLanguage.English;

    /// <summary>语言切换完成时触发（参数已更新为新语言）。</summary>
    public static event Action? LanguageChanged;

    public static AppLanguage DetectSystemLanguage()
    {
        string two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(two, "zh", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Chinese
            : AppLanguage.English;
    }

    public static void SetLanguage(AppLanguage language)
    {
        if (_current == language) return;
        _current = language;
        LanguageChanged?.Invoke();
    }

    private static string T(string zh, string en) => _current == AppLanguage.English ? en : zh;

    // ------------------------------------------------------------------ 窗口与头部

    public static string AppTitle => T("声聚 SpeakerSync · 多扬声器同步播放器", "SpeakerSync · Multi-Speaker Sync Player");
    public static string AppName => T("声聚 SpeakerSync", "SpeakerSync");
    public static string BrandTitle => T("声聚", "SpeakerSync");
    public static string BrandBadge => T("SpeakerSync", "");
    public static string Tagline => T("多扬声器同步播放器", "Multi-Speaker Sync Player");

    public static string StatusReady => T("就绪", "Ready");
    public static string StatusPaused => T("已暂停", "Paused");
    public static string StatusWaiting => T("等待扬声器接入", "Waiting for speakers");
    public static string StatusPlaying(int sinks) => T($"同步播放中 · {sinks} 台扬声器", $"Playing in sync · {sinks} speakers");

    public static string SummaryPaused(int selected) => T($"已暂停 · {selected} 台设备已释放", $"Paused · {selected} devices released");
    public static string SummaryWaiting => T("等待扬声器接入", "Waiting for speakers");
    public static string SummaryPlaying(int sinks) => T($"同步中 · {sinks} 台设备锁定主时钟", $"In sync · {sinks} devices on master clock");
    public static string SummaryIdleNoSource => T("空闲 · 等待选择音源", "Idle · waiting for a source");
    public static string SummaryIdle => T("空闲 · 等待播放", "Idle · ready to play");

    public static string SelectedCount(int selected, int total) => T($"已选 {selected} / 共 {total}", $"Selected {selected} / {total}");
    public static string OutputSpeakers => T("输出扬声器", "Output Speakers");
    public static string AutoInclude => T("自动纳入新设备", "Auto-add new devices");
    public static string Refresh => T("刷新", "Refresh");

    public static string UnhandledError(string message) => T("程序遇到未处理的错误：\n" + message, "Unexpected error:\n" + message);

    // ------------------------------------------------------------------ 卡片状态

    public static string CardExcluded => T("系统音源捕获端 · 已跳过（防回授）", "System audio capture · skipped (anti-feedback)");
    public static string CardDisabled => T("未启用", "Not enabled");
    public static string CardSelectedReady => T("已选择 · 待播放", "Selected · ready");
    public static string CardPaused => T("已暂停", "Paused");
    public static string CardConnecting => T("正在连接输出…", "Connecting output…");
    public static string CardSyncStatus(double bufferedMs, string ppm)
        => T($"同步中 · 缓冲 {bufferedMs:0} ms · 校正 {ppm}", $"In sync · buffer {bufferedMs:0} ms · corr {ppm}");
    public static string CardUnderrun(long frames) => T($" · 欠载 {frames}", $" · underrun {frames}");
    public static string CardConnectFailed(string error) => T("连接失败，自动重试中：" + error, "Connection failed, retrying: " + error);
    public static string CardOpenFailedHint(string error) => T("打开失败原因：" + error, "Open failed: " + error);

    // ------------------------------------------------------------------ 提示条（Toast）

    public static string ToastDisconnectedWaiting(string name)
        => T($"已断开：{name}，正在等待其它扬声器接入", $"Disconnected: {name} — waiting for other speakers");
    public static string ToastDisconnectedOthers(string name)
        => T($"已断开：{name}，其余扬声器继续同步", $"Disconnected: {name} — others keep playing");
    public static string ToastDisconnected(string name) => T($"已断开：{name}", $"Disconnected: {name}");
    public static string ToastSpeakerDisconnected(string name) => T($"扬声器已断开：{name}", $"Speaker disconnected: {name}");
    public static string ToastConnectedExcluded(string name)
        => T($"已接入：{name}（系统音源捕获端，已跳过）", $"Connected: {name} (system capture — skipped)");
    public static string ToastConnectedAuto(string name)
        => T($"已接入：{name}，已自动加入同步", $"Connected: {name} — added automatically");
    public static string ToastConnectedIdle(string name) => T($"已接入：{name}（未启用）", $"Connected: {name} (not enabled)");
    public static string ToastAllDisabledWaiting
        => T("已取消全部扬声器，正在等待重新启用", "All speakers disabled — waiting to be re-enabled");
    public static string ToastNoSpeakerWaiting
        => T("尚未启用扬声器，已进入等待；接入或勾选扬声器后自动开始", "No speakers enabled — waiting; playback starts once a speaker is available");
    public static string ToastFileLoadedNoSpeaker
        => T("文件已载入；启用至少一台扬声器后即可同步播放", "File loaded; enable at least one speaker to start synced playback");
    public static string ToastDefaultDeviceRemoved
        => T("默认播放设备已移除，系统声音捕获已停止", "Default playback device removed — system audio capture stopped");
    public static string ToastLoopbackReconnected
        => T("默认输出设备已切换，系统声音捕获已重新连接", "Default output changed — system audio capture reconnected");
    public static string ToastLoopbackSwitchFailed(string message)
        => T("切换系统声音捕获失败：" + message, "Failed to switch system audio capture: " + message);
    public static string ToastRefreshDone => T("已刷新扬声器列表", "Speaker list refreshed");
    public static string ToastPlaybackCompleted => T("播放完成", "Playback finished");
    public static string ToastUnsupportedDrop
        => T("不支持的文件类型，请选择 WAV / MP3 / FLAC / M4A / AAC / WMA / AIFF 音频文件",
            "Unsupported file type. Choose WAV / MP3 / FLAC / M4A / AAC / WMA / AIFF audio.");
    public static string ErrorLoadFile(string message) => T("无法载入音频：" + message, "Could not load audio: " + message);
    public static string ErrorCaptureSystem(string message) => T("无法捕获系统声音：" + message, "Could not capture system audio: " + message);
    public static string ErrorNoDefaultPlayback => T("未找到可用的默认播放设备，无法捕获系统声音。", "No default playback device available for system audio capture.");
    public static string DefaultOutputDeviceName => T("默认输出设备", "Default output device");
    public static string FileDialogTitle => T("选择音频文件", "Choose an audio file");
    public static string FileDialogFilter => T(
        "音频文件|*.wav;*.mp3;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.mp4|所有文件|*.*",
        "Audio files|*.wav;*.mp3;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.mp4|All files|*.*");

    // ------------------------------------------------------------------ 音源面板

    public static string SourceTitle => T("音频来源", "Audio Source");
    public static string TabFile => T("音频文件", "Audio File");
    public static string TabSystem => T("系统声音", "System Audio");
    public static string TabTestTone => T("测试音", "Test Tone");

    public static string DropIdle => T("点击选择或拖入音频文件", "Click to choose or drop an audio file");
    public static string DropRelease => T("松开鼠标即可载入", "Release to load");
    public static string DropAnywhere => T("也可以把文件拖到窗口任意位置", "Or drop a file anywhere in the window");
    public static string FileReplaceHint => T("点击更换文件 · 直接拖入新文件可替换", "Click to replace · or drop a new file");
    public static string FileHintDecoded
        => T("文件会先解码为 48 kHz / 16-bit / 立体声，再同步分发给全部已选扬声器。",
            "Files are decoded to 48 kHz / 16-bit / stereo, then synced to all selected speakers.");
    public static string FileHintHotPlug
        => T("播放中接入或拔出扬声器不会打断其它设备，新设备会从当前进度无缝汇入。",
            "Hot-plugging speakers while playing won't interrupt others; new devices join at the current position.");

    public static string SystemLoopbackTitle => T("系统声音回环", "System Audio Loopback");
    public static string SystemLoopbackDesc
        => T("捕获电脑正在播放的声音，实时同步到其它扬声器。",
            "Capture what your PC is playing and mirror it to the other speakers in real time.");
    public static string CaptureSourceLabel => T("捕获端（默认播放设备）", "Capture source (default playback device)");
    public static string UnnamedDevice => T("未命名设备", "Unnamed device");
    public static string NoDefaultPlaybackDevice => T("未找到可用的默认播放设备", "No default playback device found");
    public static string FeedbackWarning
        => T("捕获端会被自动跳过，避免把声音再次送回默认扬声器形成回授。",
            "The capture device is skipped automatically to avoid feedback into the default speakers.");
    public static string SystemHint
        => T("使用 WASAPI Loopback 捕获系统混音；切换默认输出设备时会自动重新连接捕获。",
            "Captures system audio via WASAPI Loopback; reconnects when the default output changes.");

    public static string TestTonePlaying => T("播放中", "Playing");
    public static string TestToneIdle => T("待播放", "Idle");
    public static string TestToneTitle => T("440 Hz 立体声测试音", "440 Hz Stereo Test Tone");
    public static string TestToneDesc
        => T("持续正弦波，用于快速检查每台扬声器是否同步出声、有无明显延迟。",
            "Continuous sine wave to verify that every speaker starts in sync with no obvious delay.");
    public static string ChipStereo => T("立体声", "Stereo");
    public static string TestToneHint
        => T("若蓝牙音箱明显慢半拍，可在其卡片中增加延迟补偿。",
            "If a Bluetooth speaker sounds late, add latency compensation in its card.");

    // ------------------------------------------------------------------ 扬声器卡片

    public static string DefaultOutputPrefix => T("默认输出 · ", "Default · ");
    public static string CardTune => T("调节", "Edit");
    public static string CardCollapse => T("收起", "Done");
    public static string LabelTrim => T("延迟补偿", "Delay offset");
    public static string LabelGain => T("音量微调", "Gain trim");
    public static string LabelChannel => T("声道输出", "Channel");

    public static string ChannelStereo => T("立体声", "Stereo");
    public static string ChannelLeft => T("左声道", "Left");
    public static string ChannelRight => T("右声道", "Right");
    public static string ChannelMono => T("单声道", "Mono");

    public static string PillLeft => T("仅左声道", "Left only");
    public static string PillRight => T("仅右声道", "Right only");
    public static string PillMono => T("混合单声道", "Mono mix");

    public static string HintTrim
        => T("延迟补偿用于对齐蓝牙等较慢设备：数值越大，该扬声器越晚出声。",
            "Delay offset aligns slower devices like Bluetooth speakers: higher values delay this speaker more.");
    public static string HintLeft
        => T("左声道：该扬声器两路输出口都播放左声道，适合摆在左侧的音箱。",
            "Left channel: both output ports play the left channel — ideal for a speaker placed on the left.");
    public static string HintRight
        => T("右声道：该扬声器两路输出口都播放右声道，适合摆在右侧的音箱。",
            "Right channel: both output ports play the right channel — ideal for a speaker placed on the right.");
    public static string HintMono
        => T("单声道：左右声道混合后由两路输出口播放，适合单只音箱或中置。",
            "Mono: left and right are mixed equally to both outputs — ideal for a single speaker or center.");

    // ------------------------------------------------------------------ 扬声器列表

    public static string EmptyTitle => T("未检测到可用的扬声器", "No speakers detected");
    public static string EmptySubtitle => T("请连接扬声器，或检查 Windows 声音设置。", "Connect a speaker or check Windows sound settings.");
    public static string EmptyWaiting
        => T("正在等待扬声器接入，插入后会自动开始同步。",
            "Waiting for a speaker — playback starts as soon as one is connected.");
    public static string HotplugTitle => T("热插拔已启用", "Hot-plug enabled");
    public static string HotplugDesc
        => T("插入新扬声器会自动汇入当前播放位置；拔出时其余设备继续同步。",
            "New speakers join at the current position; others keep playing when one is unplugged.");

    // ------------------------------------------------------------------ 同步引擎面板

    public static string SyncTitle => T("同步引擎", "Sync Engine");
    public static string RowClockLabel => T("主时钟", "Master clock");
    public static string RowClockValue => T("48 kHz · 16-bit · 立体声", "48 kHz · 16-bit · Stereo");
    public static string RowBufferLabel => T("输出缓冲", "Output buffer");
    public static string RowBufferValue => T("100 ms + 延迟补偿", "100 ms + delay offset");
    public static string RowDriftLabel => T("漂移校正", "Drift control");
    public static string RowDriftValue => T("自适应重采样 ±4000 ppm", "Adaptive resampling ±4000 ppm");
    public static string RowLatencyLabel => T("输出延迟", "Output latency");
    public static string RowLatencyValue => T("约 150 ms 起", "from ~150 ms");
    public static string SyncFooter
        => T("各扬声器独立缓冲、同一主时钟馈送；新设备自动汇入。",
            "Per-speaker buffers, one master clock; auto hot-plug.");

    // ------------------------------------------------------------------ 播放控制条

    public static string ProgressLabel => T("播放进度", "Progress");
    public static string LiveLabel => T("LIVE · 实时", "LIVE · Real-time");
    public static string ContinuousLabel => T("持续播放", "Continuous");
    public static string LoopLabel => T("循环", "Loop");

    // ------------------------------------------------------------------ 核心库文案（设备 / 音源 / 引擎）

    public static string KindSpeakers => T("扬声器", "Speakers");
    public static string KindHeadphones => T("耳机", "Headphones");
    public static string KindHdmi => T("HDMI / 数字输出", "HDMI / Digital Out");
    public static string KindUsb => T("USB 音频", "USB Audio");
    public static string KindBluetooth => T("蓝牙音频", "Bluetooth Audio");
    public static string KindVirtual => T("虚拟声卡", "Virtual Audio");
    public static string UnnamedAudioDevice => T("未命名音频设备", "Unnamed audio device");

    public static string ErrNoDefaultCaptureDevice
        => T("没有可用的默认播放设备，无法捕获系统声音。", "No default playback device available for system audio capture.");
    public static string ErrCaptureUnavailable => T("系统音源捕获端当前不可用。", "The system audio capture device is currently unavailable.");
    public static string ErrInitLoopback(string message) => T("无法初始化系统声音捕获：" + message, "Could not initialize system audio capture: " + message);
    public static string LoopbackName => T("系统声音", "System Audio");
    public static string LoopbackDetail(string captureName) => T($"WASAPI 回环 · 捕获端：{captureName}", $"WASAPI loopback · capture: {captureName}");
    public static string ErrUnsupportedMixFormat(int bits, string encoding)
        => T($"不支持的系统混音格式：{bits} bit / {encoding}。", $"Unsupported system mix format: {bits} bit / {encoding}.");
    public static string LoopbackInterrupted(string message) => T("系统声音捕获已中断：" + message, "System audio capture interrupted: " + message);
    public static string LoopbackInterruptedGeneric
        => T("系统声音捕获已中断（捕获设备可能已被移除或切换）。", "System audio capture interrupted (the capture device may have been removed or switched).");
    public static string ErrStartLoopback(string message) => T("无法启动系统声音捕获：" + message, "Could not start system audio capture: " + message);

    public static string ErrNoAudioFile => T("未指定音频文件。", "No audio file specified.");
    public static string ErrAudioFileNotFound(string path) => T("找不到音频文件：" + path, "Audio file not found: " + path);
    public static string ErrUnsupportedFormat(string extension)
        => T($"不支持的文件格式“{extension}”。支持：WAV、MP3、FLAC、M4A、AAC、WMA、AIFF。",
            $"Unsupported file format \"{extension}\". Supported: WAV, MP3, FLAC, M4A, AAC, WMA, AIFF.");
    public static string DetailMono => T("单声道", "Mono");
    public static string DetailStereo => T("立体声", "Stereo");
    public static string DetailChannels(int channels) => T($"{channels} 声道", $"{channels} channels");
    public static string ErrDecodeFile(string extension, string message)
        => T($"无法解码音频文件（{extension}）：{message}", $"Could not decode audio file ({extension}): {message}");

    public static string TestToneName => T("内置测试音", "Built-in Test Tone");
    public static string TestToneDetail => T("440 Hz 正弦波 · 立体声 · 48 kHz", "440 Hz sine · stereo · 48 kHz");

    public static string ErrDataTooShort => T("数据长度不足。", "Not enough data.");
    public static string ErrDestinationTooSmall => T("目标缓冲区长度不足。", "Destination buffer is too small.");
    public static string ErrInvalidChannels => T("声道数无效。", "Invalid channel count.");

    public static string ErrStopBeforeSwitchSource => T("请先停止播放再切换音源。", "Stop playback before switching the audio source.");
    public static string ErrNoSource => T("尚未设置音源。", "No audio source has been set.");
    public static string ErrStartSource(string message) => T("无法启动音源：" + message, "Could not start audio source: " + message);
    public static string ErrReadSource(string message) => T("读取音源失败：" + message, "Failed to read audio source: " + message);
    public static string ErrPlayStartFailed(string message) => T("播放启动失败：" + message, "Playback failed to start: " + message);
    public static string ErrResumeFailed(string message) => T("恢复播放失败：" + message, "Resume failed: " + message);
    public static string ErrSeekFailed(string message) => T("定位失败：" + message, "Seek failed: " + message);
    public static string ErrRebuildAfterSeek(string message)
        => T("定位后重建输出失败：" + message, "Failed to rebuild outputs after seek: " + message);
    public static string DefaultDeviceConfigName => T("音频设备", "Audio device");
    public static string ErrCannotOpenOutput => T("无法打开输出设备", "Could not open output device");
    public static string ErrStartOutput(string message) => T("启动输出失败：" + message, "Failed to start output: " + message);
    public static string ErrPlaybackInterrupted(string message) => T("播放中断：" + message, "Playback interrupted: " + message);
    public static string ErrDeviceUnavailable => T("设备当前不可用", "Device is currently unavailable");
}
