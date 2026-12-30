using NAudio.CoreAudioApi;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.Core.Devices;

public enum DeviceKind
{
    Speakers,
    Headphones,
    Hdmi,
    Usb,
    Bluetooth,
    Virtual,
}

/// <summary>一个处于 Active 状态的 Windows 音频输出端点（扬声器）。</summary>
public sealed class DeviceInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string AdapterName { get; init; }
    public DeviceKind Kind { get; init; }
    public bool IsDefault { get; init; }

    public string KindLabel => Kind switch
    {
        DeviceKind.Headphones => Loc.KindHeadphones,
        DeviceKind.Hdmi => Loc.KindHdmi,
        DeviceKind.Usb => Loc.KindUsb,
        DeviceKind.Bluetooth => Loc.KindBluetooth,
        DeviceKind.Virtual => Loc.KindVirtual,
        _ => Loc.KindSpeakers,
    };
}

/// <summary>
/// 基于 Windows Core Audio 的扬声器发现服务：
///   - 通过 IMMNotificationClient 接收设备插入/拔出/状态/默认设备变化通知；
///   - 160 ms 去抖合并连续通知，再重新枚举 Active 渲染端点；
///   - 额外每 2 秒轮询一次作为兜底，防止极少数驱动漏发通知。
/// </summary>
public sealed class DeviceService : NAudio.CoreAudioApi.Interfaces.IMMNotificationClient, IDisposable
{
    private const int DebounceMs = 160;
    private const int PollIntervalMs = 2000;

    private readonly MMDeviceEnumerator _callbackEnumerator;
    private readonly Timer _debounceTimer;
    private readonly Timer _pollTimer;
    private readonly object _sync = new();
    private string _fingerprint = string.Empty;
    private bool _disposed;

    public event Action<IReadOnlyList<DeviceInfo>>? DevicesChanged;

    public DeviceService()
    {
        _callbackEnumerator = new MMDeviceEnumerator();
        _callbackEnumerator.RegisterEndpointNotificationCallback(this);
        _debounceTimer = new Timer(_ => RefreshIfChanged(force: false), null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new Timer(_ => RefreshIfChanged(force: false), null, PollIntervalMs, PollIntervalMs);
    }

    public IReadOnlyList<DeviceInfo> GetActiveRenderDevices()
    {
        var result = new List<DeviceInfo>();
        string? defaultId = GetDefaultRenderDeviceId();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (MMDevice device in devices)
            {
                try
                {
                    string id = device.ID;
                    string name = Clean(device.FriendlyName);
                    string adapter = Clean(device.DeviceFriendlyName);
                    if (string.IsNullOrWhiteSpace(name)) name = adapter.Length > 0 ? adapter : Loc.UnnamedAudioDevice;
                    if (string.Equals(adapter, name, StringComparison.OrdinalIgnoreCase)) adapter = string.Empty;
                    result.Add(new DeviceInfo
                    {
                        Id = id,
                        Name = name,
                        AdapterName = adapter,
                        Kind = Classify(name + " " + adapter),
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                    });
                }
                catch
                {
                    // 设备在枚举过程中被拔出时忽略该项，下一轮通知会再次刷新。
                }
                finally
                {
                    try { device.Dispose(); } catch { }
                }
            }
        }
        catch
        {
            // 音频服务瞬时不可用时返回空列表，由后续轮询恢复。
        }

        result.Sort((a, b) =>
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
        });
        return result;
    }

    public string? GetDefaultRenderDeviceId()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }

    public string? GetDefaultRenderDeviceName()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return Clean(device.FriendlyName);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>立即强制枚举并通知订阅者（用于“刷新”按钮）。</summary>
    public void RefreshNow() => RefreshIfChanged(force: true);

    private void RefreshIfChanged(bool force)
    {
        if (_disposed) return;
        try
        {
            var devices = GetActiveRenderDevices();
            string fingerprint = BuildFingerprint(devices);
            lock (_sync)
            {
                if (_disposed) return;
                if (!force && fingerprint == _fingerprint) return;
                _fingerprint = fingerprint;
            }
            DevicesChanged?.Invoke(devices);
        }
        catch
        {
            // 通知/轮询线程上的异常不得向外传播。
        }
    }

    private void ScheduleRefresh()
    {
        if (_disposed) return;
        try { _debounceTimer.Change(DebounceMs, Timeout.Infinite); } catch { }
    }

    private static string BuildFingerprint(IReadOnlyList<DeviceInfo> devices)
    {
        return string.Join("\n", devices.Select(d => $"{d.Id}|{d.Name}|{d.AdapterName}|{(d.IsDefault ? 1 : 0)}"));
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Replace("\0", string.Empty).Trim();
    }

    private static DeviceKind Classify(string text)
    {
        string s = text.ToLowerInvariant();
        if (ContainsAny(s, "virtual", "虚拟", "voicemeeter", "vb-audio", "cable", "steam streaming", "wave link"))
            return DeviceKind.Virtual;
        if (ContainsAny(s, "bluetooth", "蓝牙", "hands-free", "hands free", "airpods", "buds", "freebuds"))
            return DeviceKind.Bluetooth;
        if (ContainsAny(s, "耳机", "headphone", "headset", "earphone", "earbuds"))
            return DeviceKind.Headphones;
        if (ContainsAny(s, "hdmi", "nvidia", "display", "显示器", "数字输出", "digital output", "spdif", "电视"))
            return DeviceKind.Hdmi;
        if (ContainsAny(s, "usb")) return DeviceKind.Usb;
        return DeviceKind.Speakers;
    }

    private static bool ContainsAny(string text, params string[] keys)
    {
        foreach (string key in keys)
            if (text.Contains(key, StringComparison.Ordinal)) return true;
        return false;
    }

    // ---- IMMNotificationClient：回调线程上只做去抖调度 ----

    public void OnDeviceAdded(string pwstrDeviceId) { ScheduleRefresh(); }

    public void OnDeviceRemoved(string pwstrDeviceId) { ScheduleRefresh(); }

    public void OnDeviceStateChanged(string pwstrDeviceId, DeviceState newState) { ScheduleRefresh(); }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string pwstrDefaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) ScheduleRefresh();
    }

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }
        try { _pollTimer.Dispose(); } catch { }
        try { _debounceTimer.Dispose(); } catch { }
        try { _callbackEnumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        try { _callbackEnumerator.Dispose(); } catch { }
    }
}
