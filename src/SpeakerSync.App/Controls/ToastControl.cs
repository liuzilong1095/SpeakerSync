using System.Drawing.Drawing2D;

namespace SpeakerSync.App.Controls;

internal enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>顶部悬浮提示条：用于反馈扬声器接入/断开、播放完成与错误信息。</summary>
internal sealed class ToastControl : DpiControl
{
    private readonly System.Windows.Forms.Timer _timer;
    private string _message = string.Empty;
    private ToastKind _kind = ToastKind.Info;
    private float _logicalWidth = 360f;

    public ToastControl()
    {
        BackColor = Theme.Bg;
        Visible = false;
        _timer = new System.Windows.Forms.Timer { Interval = 3400 };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Visible = false;
        };
    }

    public void ShowMessage(string message, ToastKind kind, Control parent, int durationMs = 3400)
    {
        _message = message ?? string.Empty;
        _kind = kind;

        float textWidth;
        using (Graphics g = CreateGraphics())
        {
            g.ScaleTransform(S, S);
            textWidth = Theme.MeasureWidth(g, _message, Theme.Font(12.2f));
        }
        _logicalWidth = Math.Clamp(textWidth + 68f, 240f, 680f);
        int w = (int)Math.Round(_logicalWidth * S);
        int h = (int)Math.Round(42f * S);
        Width = w;
        Height = h;
        PositionIn(parent);
        Visible = true;
        BringToFront();
        Invalidate();
        _timer.Stop();
        _timer.Interval = durationMs;
        _timer.Start();
    }

    public void PositionIn(Control parent)
    {
        float s = S;
        float parentLogicalW = parent.ClientSize.Width / s;
        int x = (int)Math.Round((parentLogicalW - _logicalWidth) / 2f * s);
        int y = (int)Math.Round(16f * s);
        Location = new Point(Math.Max(0, x), y);
    }

    public void HideToast()
    {
        _timer.Stop();
        Visible = false;
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        // 柔和外圈
        Theme.DrawRoundRect(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 21f, Theme.Alpha(GetAccent(), 46), 4f);
        Theme.FillRoundRect(g, new RectangleF(2f, 2f, w - 4f, h - 4f), 19f, Color.FromArgb(22, 32, 46));
        Theme.DrawRoundRect(g, new RectangleF(2.5f, 2.5f, w - 5f, h - 5f), 18.5f, Theme.Alpha(GetAccent(), 110), 1.1f);

        Color accent = GetAccent();
        float cx = 24f, cy = h / 2f;
        Theme.DrawCircle(g, cx, cy, 10.5f, Theme.Alpha(accent, 34));
        DrawIcon(g, cx, cy, accent);
        Theme.DrawText(g, _message, Theme.Font(12.2f), new RectangleF(44f, 0, w - 44f - 18f, h), Theme.Text);
    }

    private Color GetAccent() => _kind switch
    {
        ToastKind.Success => Theme.Accent,
        ToastKind.Warning => Theme.Warning,
        ToastKind.Error => Theme.Danger,
        _ => Theme.AccentBlue,
    };

    private void DrawIcon(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        switch (_kind)
        {
            case ToastKind.Success:
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 4.4f, cy + 0.2f), new PointF(cx - 1.2f, cy + 3.4f), new PointF(cx + 4.6f, cy - 3.2f),
                });
                break;
            case ToastKind.Error:
                g.DrawLine(pen, cx - 3.8f, cy - 3.8f, cx + 3.8f, cy + 3.8f);
                g.DrawLine(pen, cx + 3.8f, cy - 3.8f, cx - 3.8f, cy + 3.8f);
                break;
            case ToastKind.Warning:
                g.DrawLine(pen, cx, cy - 4.6f, cx, cy + 1.0f);
                using (var brush = new SolidBrush(color)) g.FillEllipse(brush, cx - 1.3f, cy + 3.0f, 2.6f, 2.6f);
                break;
            default:
                g.DrawLine(pen, cx, cy - 0.6f, cx, cy + 4.2f);
                using (var brush = new SolidBrush(color)) g.FillEllipse(brush, cx - 1.3f, cy - 4.8f, 2.6f, 2.6f);
                break;
        }
    }
}
