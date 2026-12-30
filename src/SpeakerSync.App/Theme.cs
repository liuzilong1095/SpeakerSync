using System.Drawing.Drawing2D;
using System.Drawing.Text;
using SpeakerSync.Core.Devices;

namespace SpeakerSync.App;

internal static class Theme
{
    // ---- 配色 ----
    public static readonly Color Bg = Color.FromArgb(11, 16, 23);
    public static readonly Color BgDeep = Color.FromArgb(8, 12, 18);
    public static readonly Color Surface = Color.FromArgb(18, 26, 37);
    public static readonly Color SurfaceRaised = Color.FromArgb(22, 32, 45);
    public static readonly Color SurfaceHover = Color.FromArgb(26, 38, 53);
    public static readonly Color SurfaceSelected = Color.FromArgb(24, 38, 50);
    public static readonly Color Border = Color.FromArgb(32, 46, 63);
    public static readonly Color BorderSoft = Color.FromArgb(25, 36, 50);
    public static readonly Color BorderStrong = Color.FromArgb(48, 68, 92);

    public static readonly Color Text = Color.FromArgb(242, 247, 252);
    public static readonly Color TextSecondary = Color.FromArgb(166, 181, 200);
    public static readonly Color TextMuted = Color.FromArgb(108, 124, 144);
    public static readonly Color TextFaint = Color.FromArgb(74, 90, 110);

    public static readonly Color Accent = Color.FromArgb(88, 227, 193);
    public static readonly Color AccentDeep = Color.FromArgb(45, 170, 143);
    public static readonly Color AccentBlue = Color.FromArgb(112, 168, 255);
    public static readonly Color AccentPurple = Color.FromArgb(167, 139, 250);
    public static readonly Color AccentOrange = Color.FromArgb(251, 176, 99);
    public static readonly Color AccentPink = Color.FromArgb(244, 114, 182);
    public static readonly Color Warning = Color.FromArgb(246, 193, 119);
    public static readonly Color Danger = Color.FromArgb(255, 123, 123);

    public static Color Alpha(Color color, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);

    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    // ---- 字体（逻辑像素，随控件 DPI 变换缩放） ----
    private static readonly Dictionary<(float, FontStyle), Font> FontCache = new();
    private static readonly string FamilyName = ResolveFamily();

    private static string ResolveFamily()
    {
        foreach (string candidate in new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" })
        {
            try
            {
                using var f = new FontFamily(candidate);
                return candidate;
            }
            catch { /* 尝试下一个 */ }
        }
        return FontFamily.GenericSansSerif.Name;
    }

    public static Font Font(float pixelSize, FontStyle style = FontStyle.Regular)
    {
        var key = (pixelSize, style);
        if (!FontCache.TryGetValue(key, out Font? font))
        {
            font = new Font(FamilyName, pixelSize, style, GraphicsUnit.Pixel);
            FontCache[key] = font;
        }
        return font;
    }

    // ---- 绘图辅助 ----
    public static GraphicsPath RoundRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
        if (r <= 0.01f)
        {
            path.AddRectangle(rect);
            return path;
        }
        float d = r * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundRect(Graphics g, RectangleF rect, float radius, Color color)
    {
        using GraphicsPath path = RoundRect(rect, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void FillRoundRect(Graphics g, RectangleF rect, float radius, Brush brush)
    {
        using GraphicsPath path = RoundRect(rect, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundRect(Graphics g, RectangleF rect, float radius, Color color, float width = 1f)
    {
        using GraphicsPath path = RoundRect(rect, radius);
        using var pen = new Pen(color, width) { Alignment = PenAlignment.Center };
        g.DrawPath(pen, path);
    }

    public static void DrawDashedRoundRect(Graphics g, RectangleF rect, float radius, Color color, float width = 1.2f, float dash = 4f, float gap = 4f)
    {
        using GraphicsPath path = RoundRect(rect, radius);
        using var pen = new Pen(color, width) { DashPattern = new[] { dash, gap }, DashCap = DashCap.Round };
        g.DrawPath(pen, path);
    }

    public static void DrawText(Graphics g, string? text, Font font, RectangleF rect, Color color,
        StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool ellipsis = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = h,
            LineAlignment = v,
            Trimming = ellipsis ? StringTrimming.EllipsisCharacter : StringTrimming.None,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
        };
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, rect, format);
    }

    public static void DrawWrappedText(Graphics g, string? text, Font font, RectangleF rect, Color color, float lineHeight, int maxLines = 4)
        => DrawTextWrapped(g, text, font, rect, color, lineHeight, maxLines);

    public static void DrawTextWrapped(Graphics g, string? text, Font font, RectangleF rect, Color color, float lineHeight, int maxLines = 4)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Near,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        using var brush = new SolidBrush(color);
        // 按宽度手动折行（中英文混排），限制行数。
        var lines = WrapLines(g, text, font, rect.Width, maxLines);
        for (int i = 0; i < lines.Count; i++)
        {
            g.DrawString(lines[i], font, brush, new RectangleF(rect.X, rect.Y + i * lineHeight, rect.Width, lineHeight + 2), format);
        }
    }

    public static List<string> WrapLines(Graphics g, string text, Font font, float maxWidth, int maxLines)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text) || maxLines <= 0) return lines;

        var current = new System.Text.StringBuilder();
        bool truncated = false;

        void FlushLine()
        {
            lines.Add(current.ToString().TrimEnd());
            current.Clear();
        }

        foreach (char ch in text)
        {
            if (ch == '\r') continue;
            if (ch == '\n')
            {
                FlushLine();
                if (lines.Count >= maxLines)
                {
                    truncated = true;
                    break;
                }
                continue;
            }
            if (current.Length == 0 && ch == ' ') continue; // 行首不保留空格

            current.Append(ch);
            if (current.Length > 1 && MeasureWidth(g, current.ToString(), font) > maxWidth)
            {
                current.Length--; // 先去掉溢出的字符
                char overflow = ch;
                int breakAt = -1;

                // 英文等以空格分词的语言：优先在最近的空格处换行，避免把单词拆成两半
                if (overflow != ' ' && !IsCjk(overflow))
                {
                    string line = current.ToString();
                    int sp = line.LastIndexOf(' ');
                    if (sp > 0 && sp >= line.Length / 2) breakAt = sp;
                }

                if (breakAt > 0)
                {
                    string rest = current.ToString(breakAt + 1, current.Length - breakAt - 1);
                    current.Length = breakAt;
                    FlushLine();
                    if (lines.Count >= maxLines)
                    {
                        truncated = true;
                        break;
                    }
                    current.Append(rest);
                    current.Append(overflow);
                }
                else
                {
                    FlushLine();
                    if (lines.Count >= maxLines)
                    {
                        truncated = true;
                        break;
                    }
                    current.Append(overflow);
                }
            }
        }

        if (!truncated && current.Length > 0)
        {
            if (lines.Count < maxLines) lines.Add(current.ToString().TrimEnd());
            else truncated = true;
        }

        if (truncated && lines.Count > 0)
        {
            string last = lines[^1];
            while (last.Length > 1 && MeasureWidth(g, last + "…", font) > maxWidth)
                last = last[..^1];
            lines[^1] = last.TrimEnd() + "…";
        }
        return lines;
    }

    /// <summary>是否为中日韩文字或全角标点（这些字符可以逐字换行）。</summary>
    private static bool IsCjk(char ch) => ch >= 0x2E80;

    public static float MeasureWidth(Graphics g, string text, Font font)
        => g.MeasureString(text, font, 10000, StringFormat.GenericTypographic).Width;

    public static float MeasureHeight(Graphics g, string text, Font font)
        => g.MeasureString(text, font, 10000, StringFormat.GenericTypographic).Height;

    public static void DrawCircle(Graphics g, float cx, float cy, float r, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, cx - r, cy - r, r * 2, r * 2);
    }

    public static void DrawRing(Graphics g, float cx, float cy, float r, Color color, float width)
    {
        using var pen = new Pen(color, width);
        g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
    }

    public static Color KindAccent(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => AccentBlue,
        DeviceKind.Hdmi => AccentPurple,
        DeviceKind.Usb => AccentOrange,
        DeviceKind.Bluetooth => AccentBlue,
        DeviceKind.Virtual => Color.FromArgb(148, 163, 184),
        _ => Accent,
    };

    /// <summary>在指定方块内绘制设备类型图标（圆角底色 + 线性图标）。</summary>
    public static void DrawDeviceTile(Graphics g, RectangleF tile, DeviceKind kind, bool dimmed = false)
    {
        Color accent = KindAccent(kind);
        Color tileBg = Alpha(accent, dimmed ? 16 : 30);
        FillRoundRect(g, tile, 12f, tileBg);
        DrawRoundRect(g, new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1, tile.Height - 1), 12f, Alpha(accent, dimmed ? 24 : 52));

        // 图标区域 24x24 居中
        float scale = Math.Min(tile.Width, tile.Height) / 44f * 1.0f;
        float ix = tile.X + (tile.Width - 24f * scale) / 2f;
        float iy = tile.Y + (tile.Height - 24f * scale) / 2f;
        GraphicsState state = g.Save();
        g.TranslateTransform(ix, iy);
        g.ScaleTransform(scale, scale);
        Color ink = dimmed ? Alpha(accent, 120) : accent;
        DrawDeviceGlyph(g, kind, ink);
        g.Restore(state);
    }

    private static void DrawDeviceGlyph(Graphics g, DeviceKind kind, Color color)
    {
        using var pen = new Pen(color, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        switch (kind)
        {
            case DeviceKind.Headphones:
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(4.5f, 14.5f, 4.5f, 3.5f, 19.5f, 3.5f, 19.5f, 14.5f);
                    g.DrawPath(pen, path);
                }
                FillRoundRect(g, new RectangleF(3f, 13f, 4.6f, 7.5f), 2.2f, brush);
                FillRoundRect(g, new RectangleF(16.4f, 13f, 4.6f, 7.5f), 2.2f, brush);
                break;
            case DeviceKind.Hdmi:
                DrawRoundRect(g, new RectangleF(2.8f, 4.5f, 18.4f, 12f), 2.2f, color, 1.9f);
                g.DrawLine(pen, 12f, 16.8f, 12f, 20f);
                g.DrawLine(pen, 8f, 20f, 16f, 20f);
                break;
            case DeviceKind.Usb:
                // USB 插头
                DrawRoundRect(g, new RectangleF(7.2f, 8.5f, 9.6f, 11.5f), 2.2f, color, 1.9f);
                g.DrawLine(pen, 9.8f, 8.5f, 9.8f, 4.2f);
                g.DrawLine(pen, 14.2f, 8.5f, 14.2f, 4.2f);
                g.DrawLine(pen, 12f, 12f, 12f, 16.5f);
                g.DrawLine(pen, 10f, 14.2f, 12f, 16.5f);
                g.DrawLine(pen, 14f, 14.2f, 12f, 16.5f);
                break;
            case DeviceKind.Bluetooth:
                g.DrawLine(pen, 11.6f, 3.6f, 11.6f, 20.4f);
                g.DrawLines(pen, new[] { new PointF(6.8f, 7.6f), new PointF(16.4f, 16.4f), new PointF(11.6f, 20.4f), new PointF(11.6f, 3.6f), new PointF(16.4f, 7.6f), new PointF(6.8f, 16.4f) });
                break;
            case DeviceKind.Virtual:
                g.DrawLine(pen, 3.5f, 7f, 20.5f, 7f);
                g.DrawLine(pen, 3.5f, 12f, 20.5f, 12f);
                g.DrawLine(pen, 3.5f, 17f, 20.5f, 17f);
                g.FillEllipse(brush, 8.2f - 2.2f, 7f - 2.2f, 4.4f, 4.4f);
                g.FillEllipse(brush, 15.2f - 2.2f, 12f - 2.2f, 4.4f, 4.4f);
                g.FillEllipse(brush, 10.2f - 2.2f, 17f - 2.2f, 4.4f, 4.4f);
                break;
            default: // Speakers
                FillRoundRect(g, new RectangleF(2.8f, 8f, 6.2f, 8f), 1.8f, brush);
                using (var cone = new GraphicsPath())
                {
                    cone.AddPolygon(new[]
                    {
                        new PointF(8.2f, 10.6f), new PointF(13.4f, 6.6f), new PointF(13.4f, 17.4f), new PointF(8.2f, 13.4f),
                    });
                    g.FillPath(brush, cone);
                }
                using (var wave1 = new GraphicsPath())
                {
                    wave1.AddArc(12.6f, 9.2f, 5.2f, 5.6f, -58, 116);
                    g.DrawPath(pen, wave1);
                }
                using (var wave2 = new GraphicsPath())
                {
                    wave2.AddArc(12.2f, 6.2f, 9.6f, 11.6f, -52, 104);
                    g.DrawPath(pen, wave2);
                }
                break;
        }
    }

    /// <summary>绘制品牌标志（圆角渐变方块 + 声波柱），与 app.ico 保持一致。</summary>
    public static void DrawLogo(Graphics g, RectangleF rect)
    {
        using GraphicsPath path = RoundRect(rect, rect.Width * 0.24f);
        using var gradient = new LinearGradientBrush(rect, Color.FromArgb(89, 227, 193), Color.FromArgb(104, 158, 255), 55f);
        g.FillPath(gradient, path);

        float[] heights = { 0.24f, 0.48f, 0.72f, 0.48f, 0.24f };
        float barW = rect.Width * 0.115f;
        float gap = rect.Width * 0.075f;
        float total = heights.Length * barW + (heights.Length - 1) * gap;
        float x = rect.X + (rect.Width - total) / 2f;
        float cy = rect.Y + rect.Height / 2f;
        using var barBrush = new SolidBrush(Color.FromArgb(12, 21, 32));
        foreach (float hf in heights)
        {
            float h = rect.Height * hf;
            FillRoundRect(g, new RectangleF(x, cy - h / 2f, barW, h), barW / 2f, barBrush);
            x += barW + gap;
        }
    }

    // ---- 小图标 ----
    public static void DrawChevron(Graphics g, float cx, float cy, float size, Color color, bool up, float width = 1.8f)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float dy = up ? size * 0.35f : -size * 0.35f;
        g.DrawLines(pen, new[]
        {
            new PointF(cx - size * 0.5f, cy + dy),
            new PointF(cx, cy - dy),
            new PointF(cx + size * 0.5f, cy + dy),
        });
    }

    public static void DrawCheck(Graphics g, RectangleF box, bool selected, bool hover, Color accent, bool excluded = false)
    {
        float r = 7f;
        if (excluded)
        {
            FillRoundRect(g, box, r, Color.FromArgb(28, 38, 52));
            DrawRoundRect(g, new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), r, Border);
            using var pen = new Pen(TextMuted, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, box.X + 6.5f, box.Y + box.Height / 2f, box.Right - 6.5f, box.Y + box.Height / 2f);
            return;
        }
        if (selected)
        {
            FillRoundRect(g, box, r, accent);
            using var pen = new Pen(Color.FromArgb(9, 20, 24), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.70f),
                new PointF(box.X + box.Width * 0.77f, box.Y + box.Height * 0.32f),
            });
        }
        else
        {
            FillRoundRect(g, box, r, hover ? Color.FromArgb(26, 38, 53) : Color.FromArgb(18, 27, 39));
            DrawRoundRect(g, new RectangleF(box.X + 0.75f, box.Y + 0.75f, box.Width - 1.5f, box.Height - 1.5f), r - 0.75f,
                hover ? BorderStrong : Border, 1.5f);
        }
    }

    public static void DrawUploadIcon(Graphics g, float cx, float cy, float size, Color color)
    {
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float half = size / 2f;
        // 托盘
        g.DrawLines(pen, new[]
        {
            new PointF(cx - half, cy + half * 0.25f),
            new PointF(cx - half, cy + half * 0.72f),
            new PointF(cx - half * 0.65f, cy + half),
            new PointF(cx + half * 0.65f, cy + half),
            new PointF(cx + half, cy + half * 0.72f),
            new PointF(cx + half, cy + half * 0.25f),
        });
        g.DrawLine(pen, cx, cy + half * 0.55f, cx, cy - half * 0.75f);
        g.DrawLines(pen, new[]
        {
            new PointF(cx - half * 0.42f, cy - half * 0.32f),
            new PointF(cx, cy - half * 0.78f),
            new PointF(cx + half * 0.42f, cy - half * 0.32f),
        });
    }

    public static void DrawMusicNote(Graphics g, float cx, float cy, float size, Color color)
    {
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        float half = size / 2f;
        g.FillEllipse(brush, cx - half * 0.72f, cy + half * 0.35f, half * 0.62f, half * 0.48f);
        g.FillEllipse(brush, cx + half * 0.10f, cy + half * 0.10f, half * 0.62f, half * 0.48f);
        g.DrawLine(pen, cx - half * 0.16f, cy + half * 0.52f, cx - half * 0.16f, cy - half * 0.62f);
        g.DrawLine(pen, cx + half * 0.66f, cy + half * 0.28f, cx + half * 0.66f, cy - half * 0.86f);
        g.DrawLine(pen, cx - half * 0.16f, cy - half * 0.62f, cx + half * 0.66f, cy - half * 0.86f);
        g.DrawLine(pen, cx - half * 0.16f, cy - half * 0.30f, cx + half * 0.66f, cy - half * 0.54f);
    }

    public static void DrawInfoIcon(Graphics g, float cx, float cy, float r, Color color)
    {
        using var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
        g.DrawLine(pen, cx, cy - r * 0.05f, cx, cy + r * 0.5f);
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, cx - 1.2f, cy - r * 0.52f, 2.4f, 2.4f);
    }
}
