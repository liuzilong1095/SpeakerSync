using System.Drawing.Drawing2D;

namespace SpeakerSync.App.Controls;

internal enum FlatButtonKind
{
    Ghost,
    Subtle,
    Primary,
}

internal sealed class FlatButton : DpiControl
{
    private bool _hover;
    private bool _pressed;

    public FlatButton()
    {
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
    }

    public new string Text { get; set; } = string.Empty;
    public FlatButtonKind Kind { get; set; } = FlatButtonKind.Ghost;
    public bool ShowRefreshIcon { get; set; }
    public Color AccentColor { get; set; } = Theme.Accent;

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        Color bg, border, fg;
        switch (Kind)
        {
            case FlatButtonKind.Primary:
                bg = _pressed ? Theme.Blend(AccentColor, Color.Black, 0.15f) : _hover ? Theme.Blend(AccentColor, Color.White, 0.12f) : AccentColor;
                border = Color.Transparent;
                fg = Color.FromArgb(9, 20, 24);
                break;
            case FlatButtonKind.Subtle:
                bg = _pressed ? Color.FromArgb(34, 48, 66) : _hover ? Color.FromArgb(30, 43, 60) : Color.FromArgb(24, 35, 50);
                border = _hover ? Theme.BorderStrong : Theme.Border;
                fg = Theme.Text;
                break;
            default:
                bg = _pressed ? Color.FromArgb(34, 48, 66) : _hover ? Color.FromArgb(28, 41, 57) : Color.FromArgb(20, 30, 43);
                border = _hover ? Theme.BorderStrong : Theme.Border;
                fg = _hover ? Theme.Text : Theme.TextSecondary;
                break;
        }

        if (!Enabled)
        {
            bg = Color.FromArgb(18, 27, 39);
            border = Theme.BorderSoft;
            fg = Theme.TextFaint;
        }

        Theme.FillRoundRect(g, new RectangleF(0, 0, w, h), 10f, bg);
        if (border.A > 0) Theme.DrawRoundRect(g, new RectangleF(0.6f, 0.6f, w - 1.2f, h - 1.2f), 9.4f, border, 1.1f);

        Font font = Theme.Font(12.2f, FontStyle.Regular);
        float textX = 0f;
        float textW = w;
        if (ShowRefreshIcon)
        {
            float iconSize = 13f;
            float totalW = iconSize + 6f + Theme.MeasureWidth(g, Text, font);
            float startX = (w - totalW) / 2f;
            float cy = h / 2f;
            using var pen = new Pen(fg, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var arc = new GraphicsPath();
            arc.AddArc(startX, cy - iconSize / 2f, iconSize, iconSize, -40, 290);
            g.DrawPath(pen, arc);
            // 箭头
            float ax = startX + iconSize * 0.86f, ay = cy - iconSize * 0.10f;
            g.DrawLines(pen, new[] { new PointF(ax - 4.6f, ay - 2.4f), new PointF(ax, ay), new PointF(ax - 2.2f, ay - 5.0f) });
            textX = startX + iconSize + 6f;
            textW = totalW - iconSize - 6f;
        }
        else
        {
            textX = 4f;
            textW = w - 8f;
        }

        Theme.DrawText(g, Text, font, new RectangleF(textX, 0, textW, h), fg, StringAlignment.Near);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool wasPressed = _pressed;
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
        if (wasPressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
    }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
}
