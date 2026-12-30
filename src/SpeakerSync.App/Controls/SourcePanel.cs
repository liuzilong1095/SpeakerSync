using System.Drawing.Drawing2D;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.App.Controls;

internal enum SourceMode
{
    File,
    System,
    TestTone,
}

internal sealed record FileDisplayInfo(string Name, string Detail, string DurationText);

/// <summary>左侧“音频来源”卡片：模式切换（音频文件 / 系统声音 / 测试音）及对应内容。</summary>
internal sealed class SourcePanel : DpiControl
{
    private const float Pad = 22f;
    private const float TabsY = 54f;
    private const float TabsH = 36f;
    private const float ContentY = 108f;

    private SourceMode _mode = SourceMode.File;
    private FileDisplayInfo? _fileInfo;
    private string? _captureName;
    private bool _captureAvailable;
    private bool _isPlaying;
    private bool _dragHover;
    private bool _hoverDrop;
    private int _hoverTab = -1;

    private static readonly SourceMode[] TabModes =
    {
        SourceMode.File,
        SourceMode.System,
        SourceMode.TestTone,
    };

    private static string TabLabel(int index) => index switch
    {
        0 => Loc.TabFile,
        1 => Loc.TabSystem,
        _ => Loc.TabTestTone,
    };

    public SourcePanel()
    {
        BackColor = Theme.Bg;
    }

    public SourceMode Mode => _mode;

    public event Action<SourceMode>? ModeChanged;
    public event Action? ChooseFileRequested;

    public void SetMode(SourceMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        _hoverDrop = false;
        Invalidate();
    }

    public void SetFileInfo(FileDisplayInfo? info)
    {
        _fileInfo = info;
        Invalidate();
    }

    public void SetCapture(string? deviceName, bool available)
    {
        _captureName = deviceName;
        _captureAvailable = available;
        Invalidate();
    }

    public void SetPlaying(bool playing)
    {
        if (_isPlaying == playing) return;
        _isPlaying = playing;
        Invalidate();
    }

    public bool DragHover
    {
        get => _dragHover;
        set { if (_dragHover != value) { _dragHover = value; Invalidate(); } }
    }

    public void TickAnimation()
    {
        if (_mode == SourceMode.TestTone && _isPlaying) Invalidate();
    }

    private RectangleF TabsRect(float w) => new(Pad, TabsY, w - Pad * 2f, TabsH);

    private RectangleF TabRect(int index, float w)
    {
        RectangleF area = TabsRect(w);
        float gap = 4f;
        float tabW = (area.Width - 8f - gap * 2f) / 3f;
        return new RectangleF(area.X + 4f + index * (tabW + gap), area.Y + 4f, tabW, area.Height - 8f);
    }

    private RectangleF DropZoneRect(float w, float h) => new(Pad, ContentY, w - Pad * 2f, 174f);

    private int HitTab(PointF p, float w)
    {
        for (int i = 0; i < TabModes.Length; i++)
            if (TabRect(i, w).Contains(p)) return i;
        return -1;
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        // 卡片背景
        Theme.FillRoundRect(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 18f, Theme.Surface);
        Theme.DrawRoundRect(g, new RectangleF(0.75f, 0.75f, w - 1.5f, h - 1.5f), 17.5f, Theme.Border, 1.1f);

        // 标题
        Theme.DrawText(g, Loc.SourceTitle, Theme.Font(17f, FontStyle.Bold), new RectangleF(Pad, 18f, 220f, 28f), Theme.Text);
        Theme.DrawText(g, "INPUT", Theme.Font(10f, FontStyle.Bold), new RectangleF(w - Pad - 70f, 22f, 70f, 20f),
            Theme.TextFaint, StringAlignment.Far);

        // 分段标签
        RectangleF tabs = TabsRect(w);
        Theme.FillRoundRect(g, tabs, 12f, Color.FromArgb(12, 19, 28));
        Theme.DrawRoundRect(g, new RectangleF(tabs.X + 0.6f, tabs.Y + 0.6f, tabs.Width - 1.2f, tabs.Height - 1.2f), 11.4f, Theme.BorderSoft, 1f);
        for (int i = 0; i < TabModes.Length; i++)
        {
            RectangleF tr = TabRect(i, w);
            bool active = (int)_mode == i;
            bool hover = _hoverTab == i;
            if (active)
            {
                Theme.FillRoundRect(g, tr, 9f, Color.FromArgb(24, 58, 56));
                Theme.DrawRoundRect(g, new RectangleF(tr.X + 0.5f, tr.Y + 0.5f, tr.Width - 1f, tr.Height - 1f), 8.5f, Theme.Alpha(Theme.Accent, 110), 1f);
            }
            else if (hover)
            {
                Theme.FillRoundRect(g, tr, 9f, Color.FromArgb(24, 36, 51));
            }
            Theme.DrawText(g, TabLabel(i), Theme.Font(12.2f, active ? FontStyle.Bold : FontStyle.Regular), tr,
                active ? Theme.Accent : hover ? Theme.Text : Theme.TextSecondary, StringAlignment.Center);
        }

        switch (_mode)
        {
            case SourceMode.File:
                DrawFileMode(g, w, h);
                break;
            case SourceMode.System:
                DrawSystemMode(g, w, h);
                break;
            default:
                DrawTestToneMode(g, w, h);
                break;
        }
    }

    private void DrawFileMode(Graphics g, float w, float h)
    {
        RectangleF zone = DropZoneRect(w, h);
        bool active = _dragHover || _hoverDrop;
        Color fill = _dragHover ? Color.FromArgb(22, 46, 46) : Color.FromArgb(13, 21, 31);
        Color border = _dragHover ? Theme.Accent : active ? Theme.BorderStrong : Color.FromArgb(40, 58, 80);
        Theme.FillRoundRect(g, zone, 14f, fill);
        Theme.DrawDashedRoundRect(g, new RectangleF(zone.X + 0.8f, zone.Y + 0.8f, zone.Width - 1.6f, zone.Height - 1.6f), 13.2f,
            _dragHover ? Theme.Accent : Color.FromArgb(62, 86, 114), 1.3f, 4.5f, 4.5f);

        if (_fileInfo == null)
        {
            float cx = w / 2f;
            float iconCy = zone.Y + 46f;
            Theme.DrawCircle(g, cx, iconCy, 25f, Theme.Alpha(Theme.Accent, _dragHover ? 46 : 28));
            Theme.DrawRing(g, cx, iconCy, 25f, Theme.Alpha(Theme.Accent, _dragHover ? 120 : 64), 1.2f);
            Theme.DrawUploadIcon(g, cx, iconCy, 22f, Theme.Accent);
            Theme.DrawText(g, _dragHover ? Loc.DropRelease : Loc.DropIdle, Theme.Font(14.5f, FontStyle.Bold),
                new RectangleF(zone.X + 12f, zone.Y + 82f, zone.Width - 24f, 24f), Theme.Text, StringAlignment.Center);
            Theme.DrawText(g, "WAV · MP3 · FLAC · M4A · AAC · WMA · AIFF", Theme.Font(11f),
                new RectangleF(zone.X + 10f, zone.Y + 110f, zone.Width - 20f, 18f), Theme.TextMuted, StringAlignment.Center);
            Theme.DrawText(g, Loc.DropAnywhere, Theme.Font(10.8f),
                new RectangleF(zone.X + 10f, zone.Y + 134f, zone.Width - 20f, 18f), Theme.TextFaint, StringAlignment.Center);
        }
        else
        {
            DrawWaveform(g, new RectangleF(zone.X + 18f, zone.Y + 22f, zone.Width - 36f, 52f), _fileInfo.Name);

            float infoY = zone.Y + 88f;
            var tile = new RectangleF(zone.X + 18f, infoY, 40f, 40f);
            Theme.FillRoundRect(g, tile, 11f, Theme.Alpha(Theme.Accent, 28));
            Theme.DrawMusicNote(g, tile.X + 20f, tile.Y + 20f, 22f, Theme.Accent);

            float textX = zone.X + 70f;
            float durationW = Math.Max(56f, Theme.MeasureWidth(g, _fileInfo.DurationText, Theme.Font(11.5f, FontStyle.Bold)) + 20f);
            float badgeX = zone.Right - 18f - durationW;
            float titleW = Math.Max(60f, badgeX - 10f - textX);
            Theme.DrawText(g, _fileInfo.Name, Theme.Font(13.8f, FontStyle.Bold), new RectangleF(textX, infoY - 2f, titleW, 22f), Theme.Text);
            Theme.DrawText(g, _fileInfo.Detail, Theme.Font(11f), new RectangleF(textX, infoY + 20f, zone.Right - 18f - textX, 18f), Theme.TextMuted);

            var badge = new RectangleF(badgeX, infoY + 2f, durationW, 24f);
            Theme.FillRoundRect(g, badge, 8f, Theme.Alpha(Theme.Accent, 22));
            Theme.DrawRoundRect(g, new RectangleF(badge.X + 0.5f, badge.Y + 0.5f, badge.Width - 1f, badge.Height - 1f), 7.5f, Theme.Alpha(Theme.Accent, 60), 1f);
            Theme.DrawText(g, _fileInfo.DurationText, Theme.Font(11.5f, FontStyle.Bold), badge, Theme.Accent, StringAlignment.Center);

            Theme.DrawText(g, Loc.FileReplaceHint, Theme.Font(10.6f),
                new RectangleF(zone.X + 18f, infoY + 48f, zone.Width - 36f, 18f), Theme.TextFaint);
        }

        float hintY = ContentY + 174f + 18f;
        DrawHintRow(g, Pad, hintY, w - Pad * 2f, Theme.Accent, Loc.FileHintDecoded);
        DrawHintRow(g, Pad, hintY + 42f, w - Pad * 2f, Theme.TextMuted, Loc.FileHintHotPlug);
    }

    private static void DrawWaveform(Graphics g, RectangleF rect, string seed)
    {
        const int bars = 44;
        float gap = 2.6f;
        float barW = (rect.Width - gap * (bars - 1)) / bars;
        uint hash = 2166136261;
        foreach (char ch in seed) { hash ^= ch; hash *= 16777619; }
        var rnd = new Random((int)(hash & 0x7fffffff));
        for (int i = 0; i < bars; i++)
        {
            float envelope = 0.35f + 0.65f * (float)Math.Sin(Math.PI * (i + 0.5f) / bars);
            float h = rect.Height * Math.Clamp((0.25f + 0.75f * (float)rnd.NextDouble()) * envelope, 0.12f, 1f);
            var bar = new RectangleF(rect.X + i * (barW + gap), rect.Y + (rect.Height - h) / 2f, barW, h);
            float t = i / (float)(bars - 1);
            Color c = Theme.Blend(Theme.Accent, Theme.AccentBlue, t);
            Theme.FillRoundRect(g, bar, Math.Min(barW / 2f, 2f), Theme.Alpha(c, 150));
        }
    }

    private void DrawSystemMode(Graphics g, float w, float h)
    {
        // 顶部说明卡
        var top = new RectangleF(Pad, ContentY, w - Pad * 2f, 88f);
        Theme.FillRoundRect(g, top, 14f, Color.FromArgb(13, 21, 31));
        Theme.DrawRoundRect(g, new RectangleF(top.X + 0.6f, top.Y + 0.6f, top.Width - 1.2f, top.Height - 1.2f), 13.4f, Theme.BorderSoft, 1f);

        var tile = new RectangleF(top.X + 14f, top.Y + 20f, 46f, 46f);
        Theme.FillRoundRect(g, tile, 12f, Theme.Alpha(Theme.AccentBlue, 28));
        Theme.DrawRoundRect(g, new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f), 11.5f, Theme.Alpha(Theme.AccentBlue, 58), 1f);
        DrawLoopbackGlyph(g, tile.X + 23f, tile.Y + 23f, Theme.AccentBlue);

        Theme.DrawText(g, Loc.SystemLoopbackTitle, Theme.Font(14.5f, FontStyle.Bold), new RectangleF(top.X + 72f, top.Y + 12f, top.Width - 84f, 22f), Theme.Text);
        Theme.DrawWrappedText(g, Loc.SystemLoopbackDesc, Theme.Font(11.3f),
            new RectangleF(top.X + 72f, top.Y + 36f, top.Width - 84f, 42f), Theme.TextMuted, 17f, 2);

        // 捕获端信息
        var cap = new RectangleF(Pad, ContentY + 102f, w - Pad * 2f, 64f);
        Theme.FillRoundRect(g, cap, 12f, Color.FromArgb(16, 26, 38));
        Theme.DrawRoundRect(g, new RectangleF(cap.X + 0.6f, cap.Y + 0.6f, cap.Width - 1.2f, cap.Height - 1.2f), 11.4f, Theme.Border, 1f);
        Theme.DrawText(g, Loc.CaptureSourceLabel, Theme.Font(10.5f), new RectangleF(cap.X + 16f, cap.Y + 8f, cap.Width - 32f, 18f), Theme.TextMuted);
        Theme.DrawCircle(g, cap.X + 20f, cap.Y + 41f, 3.4f, _captureAvailable ? Theme.AccentBlue : Theme.Danger);
        Theme.DrawText(g, _captureAvailable ? (_captureName ?? Loc.UnnamedDevice) : Loc.NoDefaultPlaybackDevice,
            Theme.Font(12.4f, FontStyle.Bold), new RectangleF(cap.X + 31f, cap.Y + 30f, cap.Width - 46f, 24f),
            _captureAvailable ? Theme.Text : Theme.Danger);

        // 防回授提示
        var warn = new RectangleF(Pad, ContentY + 178f, w - Pad * 2f, 62f);
        Theme.FillRoundRect(g, warn, 12f, Theme.Alpha(Theme.Warning, 16));
        Theme.DrawRoundRect(g, new RectangleF(warn.X + 0.6f, warn.Y + 0.6f, warn.Width - 1.2f, warn.Height - 1.2f), 11.4f, Theme.Alpha(Theme.Warning, 52), 1f);
        DrawWarningGlyph(g, warn.X + 23f, warn.Y + 21f, Theme.Warning);
        Theme.DrawWrappedText(g, Loc.FeedbackWarning, Theme.Font(11.2f),
            new RectangleF(warn.X + 42f, warn.Y + 11f, warn.Width - 56f, 44f), Color.FromArgb(232, 201, 154), 17f, 3);

        DrawHintRow(g, Pad, ContentY + 256f, w - Pad * 2f, Theme.TextMuted, Loc.SystemHint);
    }

    private void DrawTestToneMode(Graphics g, float w, float h)
    {
        var box = new RectangleF(Pad, ContentY, w - Pad * 2f, 108f);
        Theme.FillRoundRect(g, box, 14f, Color.FromArgb(13, 21, 31));
        Theme.DrawRoundRect(g, new RectangleF(box.X + 0.6f, box.Y + 0.6f, box.Width - 1.2f, box.Height - 1.2f), 13.4f, Theme.BorderSoft, 1f);

        // 背景网格点
        using (var dot = new SolidBrush(Color.FromArgb(30, 46, 66)))
        {
            for (float x = box.X + 16f; x < box.Right - 8f; x += 16f)
                for (float y = box.Y + 14f; y < box.Bottom - 8f; y += 16f)
                    g.FillEllipse(dot, x, y, 1.4f, 1.4f);
        }

        double phase = _isPlaying ? Environment.TickCount64 / 1000.0 * 2.4 : 0.0;
        float midY = box.Y + box.Height / 2f;
        for (int layer = 0; layer < 3; layer++)
        {
            float amp = 26f - layer * 7f;
            float alpha = layer == 0 ? 220f : layer == 1 ? 110f : 55f;
            using var pen = new Pen(Theme.Alpha(Theme.Blend(Theme.Accent, Theme.AccentBlue, layer / 2f), (int)alpha), layer == 0 ? 2.2f : 1.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            var pts = new List<PointF>();
            float x0 = box.X + 16f, x1 = box.Right - 16f;
            float width = x1 - x0;
            for (int i = 0; i <= 90; i++)
            {
                float t = i / 90f;
                float envelope = (float)Math.Sin(Math.PI * t);
                float y = midY + (float)Math.Sin(t * Math.PI * 4.0 - phase + layer * 0.9) * amp * envelope * (0.86f + 0.14f * (float)Math.Sin(t * 9 + phase * 0.5));
                pts.Add(new PointF(x0 + width * t, y));
            }
            g.DrawCurve(pen, pts.ToArray(), 0.45f);
        }

        // 频率标签
        Theme.DrawText(g, "440 Hz", Theme.Font(11.5f, FontStyle.Bold), new RectangleF(box.X + 14f, box.Y + 10f, 80f, 20f), Theme.Alpha(Theme.Accent, 220));
        Theme.DrawText(g, _isPlaying ? Loc.TestTonePlaying : Loc.TestToneIdle, Theme.Font(10.5f), new RectangleF(box.Right - 90f, box.Y + 10f, 76f, 20f),
            _isPlaying ? Theme.Accent : Theme.TextFaint, StringAlignment.Far);

        Theme.DrawText(g, Loc.TestToneTitle, Theme.Font(15f, FontStyle.Bold), new RectangleF(Pad + 2f, ContentY + 124f, w - Pad * 2f - 4f, 24f), Theme.Text);
        Theme.DrawWrappedText(g, Loc.TestToneDesc, Theme.Font(11.4f),
            new RectangleF(Pad + 2f, ContentY + 150f, w - Pad * 2f - 4f, 40f), Theme.TextMuted, 17.5f, 2);

        // 规格标签
        float chipX = Pad + 2f;
        float chipY = ContentY + 198f;
        foreach (string chip in new[] { "48 kHz", "16-bit", Loc.ChipStereo, "−13 dBFS" })
        {
            float cw = Theme.MeasureWidth(g, chip, Theme.Font(10.8f, FontStyle.Bold)) + 18f;
            var r = new RectangleF(chipX, chipY, cw, 24f);
            Theme.FillRoundRect(g, r, 8f, Color.FromArgb(23, 35, 50));
            Theme.DrawRoundRect(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), 7.5f, Theme.Border, 1f);
            Theme.DrawText(g, chip, Theme.Font(10.8f, FontStyle.Bold), r, Theme.TextSecondary, StringAlignment.Center);
            chipX += cw + 7f;
        }

        DrawHintRow(g, Pad + 2f, ContentY + 240f, w - Pad * 2f - 4f, Theme.TextMuted, Loc.TestToneHint);
    }

    private static void DrawLoopbackGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        Theme.FillRoundRect(g, new RectangleF(cx - 13f, cy - 5f, 7f, 10f), 2f, brush);
        using (var cone = new GraphicsPath())
        {
            cone.AddPolygon(new[]
            {
                new PointF(cx - 6.4f, cy - 2.5f), new PointF(cx - 1.5f, cy - 6.8f), new PointF(cx - 1.5f, cy + 6.8f), new PointF(cx - 6.4f, cy + 2.5f),
            });
            g.FillPath(brush, cone);
        }
        using (var arc1 = new GraphicsPath()) { arc1.AddArc(cx - 3f, cy - 5.5f, 9f, 11f, -55, 110); g.DrawPath(pen, arc1); }
        using (var arc2 = new GraphicsPath()) { arc2.AddArc(cx - 4f, cy - 9.5f, 16f, 19f, -50, 100); g.DrawPath(pen, arc2); }
        // 回环箭头
        g.DrawLines(pen, new[]
        {
            new PointF(cx + 11f, cy + 9f), new PointF(cx + 6f, cy + 11f), new PointF(cx + 10f, cy + 14f),
        });
    }

    private static void DrawWarningGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(cx, cy - 8.5f), new PointF(cx + 9f, cy + 7f), new PointF(cx - 9f, cy + 7f), new PointF(cx, cy - 8.5f),
        });
        g.DrawLine(pen, cx, cy - 2.5f, cx, cy + 2.5f);
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, cx - 1.2f, cy + 4.2f, 2.4f, 2.4f);
    }

    private static void DrawHintRow(Graphics g, float x, float y, float width, Color dotColor, string text)
    {
        Theme.DrawCircle(g, x + 4f, y + 9f, 2.4f, Theme.Alpha(dotColor, 180));
        Theme.DrawWrappedText(g, text, Theme.Font(11f), new RectangleF(x + 14f, y, width - 14f, 38f), Theme.TextMuted, 17f, 2);
    }

    // ---- 鼠标交互 ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointF p = ToLogical(e.Location);
        float w = LogicalWidth;
        int tab = HitTab(p, w);
        bool drop = _mode == SourceMode.File && DropZoneRect(w, LogicalHeight).Contains(p);
        if (tab != _hoverTab || drop != _hoverDrop)
        {
            _hoverTab = tab;
            _hoverDrop = drop;
            Cursor = (tab >= 0 || drop) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverTab != -1 || _hoverDrop)
        {
            _hoverTab = -1;
            _hoverDrop = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        PointF p = ToLogical(e.Location);
        float w = LogicalWidth;

        int tab = HitTab(p, w);
        if (tab >= 0)
        {
            SourceMode mode = TabModes[tab];
            if (mode != _mode)
            {
                _mode = mode;
                _hoverDrop = false;
                Invalidate();
                ModeChanged?.Invoke(mode);
            }
            return;
        }

        if (_mode == SourceMode.File && DropZoneRect(w, LogicalHeight).Contains(p))
        {
            ChooseFileRequested?.Invoke();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Parent is IWheelHost host) host.HandleWheel(e.Delta);
    }
}
