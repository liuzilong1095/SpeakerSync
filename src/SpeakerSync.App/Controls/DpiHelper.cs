using System.Runtime.InteropServices;

namespace SpeakerSync.App.Controls;

internal static class DpiHelper
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>返回控件所在窗口的真实 DPI；在 OnLoad 早期 DeviceDpi 可能尚未更新时也能拿到正确值。</summary>
    public static float Scale(Control control)
    {
        try
        {
            if (control.IsHandleCreated)
            {
                uint dpi = GetDpiForWindow(control.Handle);
                if (dpi >= 48) return dpi / 96f;
            }
        }
        catch
        {
            // 回退到 DeviceDpi
        }
        return control.DeviceDpi / 96f;
    }
}
