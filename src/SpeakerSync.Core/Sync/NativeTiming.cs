using System.Runtime.InteropServices;

namespace SpeakerSync.Core.Sync;

/// <summary>播放期间把系统定时器精度提升到 1 ms，让馈送线程的 2 ms 节拍更稳定。</summary>
internal static class NativeTiming
{
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint period);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint period);

    public static bool TryBegin()
    {
        try { return TimeBeginPeriod(1) == 0; }
        catch { return false; }
    }

    public static void End()
    {
        try { TimeEndPeriod(1); }
        catch { /* 忽略 */ }
    }
}
