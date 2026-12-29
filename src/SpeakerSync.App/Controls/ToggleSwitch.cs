using System.Drawing.Drawing2D;

namespace SpeakerSync.App.Controls;

/// <summary>带文字标签的开关（逻辑高度 30）。</summary>
internal sealed class ToggleSwitch : DpiControl
{
    private bool _checked;
    private bool _hover;

    public ToggleSwitch()
    {
        BackColor = Theme.Bg;
        Height = 30;
        Width = 200;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(_checked);
        }
    }

    public new string Text { get; set; } = string.Empty;
    public Color AccentColor { get; set; } = Theme.Accent;

    public event Action<bool>? CheckedChanged;

    public void SetCheckedSilent(bool value)
    {
        if (_checked == value) return;
        _checked = value;
        Invalidate();
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        float cy = h / 2f;
        float trackW = 38f, trackH = 22f;
        var track = new RectangleF(0.5f, cy - trackH / 2f, trackW, trackH);
        Color accent = AccentColor;

        if (_checked)
        {
            Theme.FillRoundRect(g, track, trackH / 2f, Theme.Alpha(accent, _hover ? 255 : 235));
            float knobX = trackW - trackH / 2f;
            Theme.DrawCircle(g, knobX, cy, 7.6f, Color.FromArgb(10, 18, 28));
            // 对勾
            using var pen = new Pen(accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(knobX - 3.2f, cy + 0.2f),
                new PointF(knobX - 0.8f, cy + 2.6f),
                new PointF(knobX + 3.4f, cy - 2.4f),
            });
        }
        else
        {
            Theme.FillRoundRect(g, track, trackH / 2f, _hover ? Color.FromArgb(36, 52, 72) : Color.FromArgb(28, 40, 56));
            Theme.DrawRoundRect(g, new RectangleF(track.X + 0.6f, track.Y + 0.6f, track.Width - 1.2f, track.Height - 1.2f), trackH / 2f,
                _hover ? Theme.BorderStrong : Theme.Border, 1.2f);
            Theme.DrawCircle(g, trackH / 2f, cy, 7.4f, _hover ? Color.FromArgb(160, 176, 196) : Color.FromArgb(132, 148, 168));
        }

        if (!string.IsNullOrEmpty(Text))
        {
            Color textColor = _checked ? Theme.Text : Theme.TextSecondary;
            Theme.DrawText(g, Text, Theme.Font(12.2f), new RectangleF(trackW + 10f, 0, w - trackW - 10f, h), textColor);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            e.Handled = true;
            Checked = !Checked;
        }
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
}
