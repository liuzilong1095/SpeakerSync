using System.Drawing.Drawing2D;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Devices;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.App.Controls;

internal enum CardStatus
{
    Idle,
    Connecting,
    Playing,
    Paused,
    Error,
    Excluded,
}

/// <summary>扬声器卡片：勾选启用、显示同步状态与实时电平、展开后调节延迟补偿、音量微调与声道输出。</summary>
internal sealed class DeviceCard : DpiControl
{
    public const float CollapsedHeight = 88f;
    public const float ExpandedHeight = 232f;
    private const float CheckX = 20f, CheckY = 33f, CheckSize = 22f;
    private const float IconX = 56f, IconY = 22f, IconSize = 44f;
    private const float TextX = 114f;

    // 声道分段控件几何
    private const float ChannelRowY = 158f;
    private const float ChannelRowH = 30f;
    private const float ChannelLabelW = 78f;
    private const float ChannelSegW = 84f;
    private const float ChannelHintY = 198f;

    private static readonly OutputChannelMode[] ChannelValues =
    {
        OutputChannelMode.Stereo, OutputChannelMode.Left, OutputChannelMode.Right, OutputChannelMode.Mono,
    };

    private static string ChannelLabel(OutputChannelMode mode) => mode switch
    {
        OutputChannelMode.Left => Loc.ChannelLeft,
        OutputChannelMode.Right => Loc.ChannelRight,
        OutputChannelMode.Mono => Loc.ChannelMono,
        _ => Loc.ChannelStereo,
    };

    private readonly ModernSlider _trimSlider;
    private readonly ModernSlider _gainSlider;

    private DeviceInfo _device;
    private bool _selected;
    private bool _excluded;
    private bool _expanded;
    private string _excludedReason = string.Empty;
    private string _statusText = Loc.CardDisabled;
    private string _hintText = string.Empty;
    private CardStatus _status = CardStatus.Idle;
    private float _level;
    private bool _meterActive;
    private int _trimMs;
    private float _gainDb;
    private OutputChannelMode _channel = OutputChannelMode.Stereo;
    private bool _hover;
    private bool _hoverCheck;
    private bool _hoverExpand;
    private bool _hoverBody;
    private int _hoverChannel = -1;
    private bool _suppressSliderEvents;

    public DeviceCard(DeviceInfo device)
    {
        _device = device;
        _hintText = DefaultHint;
        BackColor = Theme.Bg;
        Margin = Padding.Empty;

        _trimSlider = new ModernSlider
        {
            Minimum = 0,
            Maximum = 500,
            Step = 10,
            BackColor = Theme.Surface,
            AccentColor = Theme.Accent,
            Visible = false,
        };
        _gainSlider = new ModernSlider
        {
            Minimum = -12,
            Maximum = 6,
            Step = 1,
            BackColor = Theme.Surface,
            AccentColor = Theme.AccentBlue,
            Visible = false,
        };
        _trimSlider.ValueChanged += v =>
        {
            if (_suppressSliderEvents) return;
            _trimMs = v;
            Invalidate();
        };
        _trimSlider.ValueCommitted += _ =>
        {
            if (_suppressSliderEvents) return;
            TrimCommitted?.Invoke(this);
        };
        _gainSlider.ValueChanged += v =>
        {
            if (_suppressSliderEvents) return;
            _gainDb = v;
            Invalidate();
            GainChanged?.Invoke(this);
        };
        Controls.Add(_trimSlider);
        Controls.Add(_gainSlider);
    }

    public DeviceInfo Device
    {
        get => _device;
        set
        {
            _device = value;
            Invalidate();
        }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; RefreshSliderColors(); Invalidate(); }
    }

    public bool Excluded
    {
        get => _excluded;
        set
        {
            if (_excluded == value) return;
            _excluded = value;
            if (_excluded)
            {
                _expanded = false;
                _hoverChannel = -1;
            }
            UpdateSliderVisibility();
            RefreshSliderColors();
            Invalidate();
        }
    }

    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            if (!_expanded) _hoverChannel = -1;
            UpdateSliderVisibility();
            Invalidate();
        }
    }

    public int TrimMs
    {
        get => _trimMs;
        set
        {
            int v = Math.Clamp(value, 0, 500);
            if (_trimMs == v && _trimSlider.Value == v) return;
            _trimMs = v;
            _suppressSliderEvents = true;
            _trimSlider.SetValueSilent(v);
            _suppressSliderEvents = false;
            Invalidate();
        }
    }

    public float GainDb
    {
        get => _gainDb;
        set
        {
            float v = Math.Clamp(value, -12f, 6f);
            int vi = (int)Math.Round(v);
            if (Math.Abs(_gainDb - v) < 0.01f && _gainSlider.Value == vi) return;
            _gainDb = v;
            _suppressSliderEvents = true;
            _gainSlider.SetValueSilent(vi);
            _suppressSliderEvents = false;
            Invalidate();
        }
    }

    public string ExcludedReason
    {
        get => _excludedReason;
        set { _excludedReason = value ?? string.Empty; Invalidate(); }
    }

    /// <summary>声道输出：立体声 / 仅左声道 / 仅右声道 / 单声道混合。</summary>
    public OutputChannelMode Channel
    {
        get => _channel;
        set
        {
            if (_channel == value) return;
            _channel = value;
            Invalidate();
        }
    }

    public float CardHeight => (_expanded && !_excluded) ? ExpandedHeight : CollapsedHeight;

    public event Action<DeviceCard>? SelectionToggled;
    public event Action<DeviceCard>? ExpandToggled;
    public event Action<DeviceCard>? TrimCommitted;
    public event Action<DeviceCard>? GainChanged;
    public event Action<DeviceCard>? ChannelChanged;

    private string DefaultHint => _channel switch
    {
        OutputChannelMode.Left => Loc.HintLeft,
        OutputChannelMode.Right => Loc.HintRight,
        OutputChannelMode.Mono => Loc.HintMono,
        _ => Loc.HintTrim,
    };

    private static Color ChannelColor(OutputChannelMode mode) => mode switch
    {
        OutputChannelMode.Left => Theme.AccentBlue,
        OutputChannelMode.Right => Theme.AccentPurple,
        OutputChannelMode.Mono => Theme.AccentOrange,
        _ => Theme.Accent,
    };

    private static string ChannelPillLabel(OutputChannelMode mode) => mode switch
    {
        OutputChannelMode.Left => Loc.PillLeft,
        OutputChannelMode.Right => Loc.PillRight,
        OutputChannelMode.Mono => Loc.PillMono,
        _ => string.Empty,
    };

    public void SetRuntime(CardStatus status, string statusText, float level, bool meterActive, string? hintOverride = null)
    {
        string hint = string.IsNullOrEmpty(hintOverride) ? DefaultHint : hintOverride!;
        level = Math.Clamp(level, 0f, 1f);
        bool changed = status != _status ||
                       statusText != _statusText ||
                       hint != _hintText ||
                       meterActive != _meterActive ||
                       Math.Abs(level - _level) > 0.006f;
        _status = status;
        _statusText = statusText;
        _hintText = hint;
        _meterActive = meterActive;
        _level = level;
        if (changed) Invalidate();
    }

    private void UpdateSliderVisibility()
    {
        bool show = _expanded && !_excluded;
        _trimSlider.Visible = show;
        _gainSlider.Visible = show;
        if (show) LayoutSliders();
    }

    private void RefreshSliderColors()
    {
        Color bg = _selected ? Theme.SurfaceSelected : Theme.Surface;
        _trimSlider.BackColor = bg;
        _gainSlider.BackColor = bg;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutSliders();
    }

    private void LayoutSliders()
    {
        if (!_trimSlider.Visible) return;
        float s = S;
        float w = LogicalWidth;
        float colGap = 20f;
        float leftX = TextX;
        float colW = Math.Max(80f, (w - leftX - 24f - colGap) / 2f);
        _trimSlider.Bounds = new Rectangle((int)Math.Round(leftX * s), (int)Math.Round(122f * s),
            (int)Math.Round(colW * s), (int)Math.Round(24f * s));
        _gainSlider.Bounds = new Rectangle((int)Math.Round((leftX + colW + colGap) * s), (int)Math.Round(122f * s),
            (int)Math.Round(colW * s), (int)Math.Round(24f * s));
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        bool expanded = _expanded && !_excluded;
        float cardH = (expanded ? ExpandedHeight : CollapsedHeight) - 1f;

        Color cardBg = _excluded
            ? Color.FromArgb(15, 22, 32)
            : _selected
                ? (_hover ? Theme.Blend(Theme.SurfaceSelected, Theme.SurfaceHover, 0.55f) : Theme.SurfaceSelected)
                : (_hover ? Theme.SurfaceRaised : Theme.Surface);
        Color borderColor = _excluded
            ? Theme.BorderSoft
            : _selected
                ? Theme.Alpha(Theme.Accent, _hover ? 140 : 96)
                : (_hover ? Theme.BorderStrong : Theme.Border);

        Theme.FillRoundRect(g, new RectangleF(0.5f, 0.5f, w - 1f, cardH), 16f, cardBg);
        Theme.DrawRoundRect(g, new RectangleF(0.75f, 0.75f, w - 1.5f, cardH - 0.5f), 15.5f, borderColor, _selected && !_excluded ? 1.4f : 1.1f);

        // 勾选框
        var checkRect = new RectangleF(CheckX, CheckY, CheckSize, CheckSize);
        Theme.DrawCheck(g, checkRect, _selected, _hoverCheck && !_excluded, Theme.Accent, _excluded);

        // 图标
        Theme.DrawDeviceTile(g, new RectangleF(IconX, IconY, IconSize, IconSize), _device.Kind, _excluded || !_selected);

        // 名称与副标题
        float titleW = Math.Max(60f, w - TextX - 112f);
        Color titleColor = _excluded ? Theme.TextMuted : _selected ? Theme.Text : Theme.TextSecondary;
        Theme.DrawText(g, _device.Name, Theme.Font(15f, FontStyle.Bold), new RectangleF(TextX, 14f, titleW, 24f), titleColor);

        string subtitle = string.IsNullOrWhiteSpace(_device.AdapterName) ? _device.KindLabel : _device.AdapterName;
        if (_device.IsDefault) subtitle = Loc.DefaultOutputPrefix + subtitle;
        Font subFont = Theme.Font(11.4f);
        Theme.DrawText(g, subtitle, subFont, new RectangleF(TextX, 38f, titleW, 18f),
            _excluded ? Theme.TextFaint : Theme.TextMuted);

        // 非立体声时在副标题后显示声道标签，收起状态也能一眼看出该扬声器只播哪一路
        if (_channel != OutputChannelMode.Stereo && !_excluded)
        {
            string pill = ChannelPillLabel(_channel);
            Font pillFont = Theme.Font(10.2f, FontStyle.Bold);
            float pillW = Theme.MeasureWidth(g, pill, pillFont) + 16f;
            float pillX = TextX + Theme.MeasureWidth(g, subtitle, subFont) + 10f;
            if (pillX + pillW <= w - 104f)
            {
                Color pc = ChannelColor(_channel);
                var pillRect = new RectangleF(pillX, 37.5f, pillW, 19f);
                Theme.FillRoundRect(g, pillRect, 9.5f, Theme.Alpha(pc, 30));
                Theme.DrawRoundRect(g, new RectangleF(pillRect.X + 0.5f, pillRect.Y + 0.5f, pillRect.Width - 1f, pillRect.Height - 1f),
                    9f, Theme.Alpha(pc, 96), 1f);
                Theme.DrawText(g, pill, pillFont, new RectangleF(pillRect.X, pillRect.Y - 0.5f, pillRect.Width, pillRect.Height),
                    pc, StringAlignment.Center);
            }
        }

        // 展开按钮
        var expandRect = ExpandRect(w);
        DrawExpandButton(g, expandRect, expanded);

        // 状态行
        Color dotColor, statusColor;
        switch (_status)
        {
            case CardStatus.Playing:
                dotColor = Theme.Accent;
                statusColor = Theme.TextSecondary;
                break;
            case CardStatus.Connecting:
                dotColor = Theme.AccentBlue;
                statusColor = Theme.AccentBlue;
                break;
            case CardStatus.Paused:
                dotColor = Theme.AccentBlue;
                statusColor = Theme.TextSecondary;
                break;
            case CardStatus.Error:
                dotColor = Theme.Danger;
                statusColor = Theme.Danger;
                break;
            case CardStatus.Excluded:
                dotColor = Theme.Warning;
                statusColor = Theme.Warning;
                break;
            default:
                dotColor = Theme.TextFaint;
                statusColor = Theme.TextMuted;
                break;
        }

        float meterX = w - 202f;
        float meterW = 100f;
        float statusY = 58f;
        Theme.DrawCircle(g, TextX + 4f, statusY + 10f, 3.2f, dotColor);
        if (_status == CardStatus.Playing && _meterActive)
        {
            float pulse = 0.5f + 0.5f * (float)Math.Sin(Environment.TickCount64 / 420.0);
            Theme.DrawRing(g, TextX + 4f, statusY + 10f, 5.2f + pulse * 1.4f, Theme.Alpha(Theme.Accent, 38), 1.2f);
        }
        float statusW = Math.Max(40f, meterX - 14f - (TextX + 14f));
        Theme.DrawText(g, _statusText, Theme.Font(11.3f), new RectangleF(TextX + 14f, statusY, statusW, 20f), statusColor);

        // 电平表：16 段
        DrawLevelMeter(g, new RectangleF(meterX, 64f, meterW, 8f));

        if (expanded)
        {
            // 分隔线
            using (var pen = new Pen(Theme.BorderSoft, 1f))
                g.DrawLine(pen, 20f, 91.5f, w - 20f, 91.5f);

            float colGap = 20f;
            float leftX = TextX;
            float colW = Math.Max(80f, (w - leftX - 24f - colGap) / 2f);
            float rightX = leftX + colW + colGap;

            DrawSliderLabels(g, leftX, 97f, colW, Loc.LabelTrim, FormatTrim(_trimMs), Theme.Accent);
            DrawSliderLabels(g, rightX, 97f, colW, Loc.LabelGain, FormatGain(_gainDb), Theme.AccentBlue);

            // 声道输出分段控件
            Theme.DrawText(g, Loc.LabelChannel, Theme.Font(11.4f), new RectangleF(leftX, ChannelRowY + 4f, ChannelLabelW - 8f, 20f),
                Theme.TextSecondary);
            DrawChannelSegments(g, ChannelTrackRect(w));

            Theme.DrawText(g, _hintText, Theme.Font(10.8f), new RectangleF(leftX, ChannelHintY, w - leftX - 24f, 20f),
                _status == CardStatus.Error ? Theme.Alpha(Theme.Danger, 210) : Theme.TextMuted);
        }
    }

    private static RectangleF ChannelTrackRect(float w)
        => new(TextX + ChannelLabelW, ChannelRowY, ChannelSegW * ChannelValues.Length, ChannelRowH);

    private void DrawChannelSegments(Graphics g, RectangleF track)
    {
        Theme.FillRoundRect(g, track, 9f, Color.FromArgb(13, 20, 29));
        Theme.DrawRoundRect(g, new RectangleF(track.X + 0.6f, track.Y + 0.6f, track.Width - 1.2f, track.Height - 1.2f),
            8.4f, Theme.Border, 1.1f);

        const float pad = 3f;
        float innerW = (track.Width - pad * 2f) / ChannelValues.Length;
        for (int i = 0; i < ChannelValues.Length; i++)
        {
            var seg = new RectangleF(track.X + pad + i * innerW, track.Y + pad, innerW, track.Height - pad * 2f);
            OutputChannelMode mode = ChannelValues[i];
            bool active = _channel == mode;
            bool hover = _hoverChannel == i && !active;
            Color accent = ChannelColor(mode);

            if (active)
                Theme.FillRoundRect(g, seg, 6.5f, accent);
            else if (hover)
                Theme.FillRoundRect(g, seg, 6.5f, Theme.SurfaceHover);

            Color fg = active ? Theme.Bg : hover ? Theme.Text : Theme.TextSecondary;
            Font font = Theme.Font(11.2f, active ? FontStyle.Bold : FontStyle.Regular);
            Theme.DrawText(g, ChannelLabel(mode), font, new RectangleF(seg.X, seg.Y - 0.5f, seg.Width, seg.Height),
                fg, StringAlignment.Center);
        }
    }

    private static void DrawSliderLabels(Graphics g, float x, float y, float colW, string label, string value, Color valueColor)
    {
        Theme.DrawText(g, label, Theme.Font(11.4f), new RectangleF(x, y, colW * 0.55f, 18f), Theme.TextSecondary);
        Theme.DrawText(g, value, Theme.Font(12f, FontStyle.Bold), new RectangleF(x + colW * 0.45f, y, colW * 0.55f, 18f),
            valueColor, StringAlignment.Far);
    }

    private RectangleF ExpandRect(float w) => new(w - 92f, 18f, 68f, 26f);

    private void DrawExpandButton(Graphics g, RectangleF rect, bool expanded)
    {
        bool disabled = _excluded;
        Color bg = disabled
            ? Color.FromArgb(18, 27, 39)
            : _hoverExpand ? Color.FromArgb(33, 47, 65) : Color.FromArgb(24, 36, 51);
        Color border = disabled ? Theme.BorderSoft : _hoverExpand ? Theme.BorderStrong : Theme.Border;
        Color fg = disabled ? Theme.TextFaint : _hoverExpand ? Theme.Text : Theme.TextSecondary;

        Theme.FillRoundRect(g, rect, 9f, bg);
        Theme.DrawRoundRect(g, new RectangleF(rect.X + 0.6f, rect.Y + 0.6f, rect.Width - 1.2f, rect.Height - 1.2f), 8.4f, border, 1.1f);
        Theme.DrawText(g, expanded ? Loc.CardCollapse : Loc.CardTune, Theme.Font(11.4f), new RectangleF(rect.X + 11f, rect.Y, 34f, rect.Height), fg);
        Theme.DrawChevron(g, rect.Right - 16f, rect.Y + rect.Height / 2f, 7.5f, fg, expanded);
    }

    private void DrawLevelMeter(Graphics g, RectangleF rect)
    {
        const int segments = 16;
        float gap = 2.4f;
        float segW = (rect.Width - gap * (segments - 1)) / segments;
        bool active = _selected && !_excluded && _meterActive;
        int lit = active ? (int)Math.Round(_level * segments) : 0;
        if (active && _level > 0.01f && lit == 0) lit = 1;

        for (int i = 0; i < segments; i++)
        {
            var seg = new RectangleF(rect.X + i * (segW + gap), rect.Y, segW, rect.Height);
            Color color;
            if (i < lit)
            {
                float t = i / (float)(segments - 1);
                color = t < 0.7f ? Theme.Blend(Theme.Accent, Theme.AccentBlue, t / 0.7f)
                    : t < 0.88f ? Theme.Warning
                    : Theme.Danger;
            }
            else
            {
                color = active ? Color.FromArgb(34, 50, 68) : Color.FromArgb(27, 39, 54);
            }
            Theme.FillRoundRect(g, seg, segW / 2f, color);
        }
    }

    private static string FormatTrim(int ms) => $"{ms} ms";

    private static string FormatGain(float db)
    {
        int v = (int)Math.Round(db);
        if (v > 0) return $"+{v} dB";
        return $"{v} dB";
    }

    // ---- 交互 ----

    private bool HitCheck(PointF p)
    {
        var r = new RectangleF(CheckX - 8f, CheckY - 8f, CheckSize + 16f, CheckSize + 16f);
        return r.Contains(p);
    }

    private bool HitExpand(PointF p) => !_excluded && ExpandRect(LogicalWidth).Contains(p);

    private bool HitBody(PointF p) => p.X < LogicalWidth - 104f && p.Y < 90f && p.Y > 10f;

    private int HitChannelSegment(PointF p)
    {
        if (!_expanded || _excluded) return -1;
        RectangleF track = ChannelTrackRect(LogicalWidth);
        if (!track.Contains(p)) return -1;
        const float pad = 3f;
        float innerW = (track.Width - pad * 2f) / ChannelValues.Length;
        int idx = (int)((p.X - track.X - pad) / innerW);
        return Math.Clamp(idx, 0, ChannelValues.Length - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointF p = ToLogical(e.Location);
        bool hc = HitCheck(p), he = HitExpand(p), hb = HitBody(p);
        int hch = HitChannelSegment(p);
        bool hover = hc || he || hb || (p.Y < 90f);
        if (hc != _hoverCheck || he != _hoverExpand || hb != _hoverBody || hover != _hover || hch != _hoverChannel)
        {
            _hoverCheck = hc;
            _hoverExpand = he;
            _hoverBody = hb;
            _hover = hover;
            _hoverChannel = hch;
            Cursor = (hc || he || hb || hch >= 0) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover || _hoverCheck || _hoverExpand || _hoverBody || _hoverChannel >= 0)
        {
            _hover = _hoverCheck = _hoverExpand = _hoverBody = false;
            _hoverChannel = -1;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        PointF p = ToLogical(e.Location);

        if (_excluded)
        {
            return;
        }

        if (HitCheck(p))
        {
            SelectionToggled?.Invoke(this);
            return;
        }

        if (HitExpand(p))
        {
            Expanded = !Expanded;
            ExpandToggled?.Invoke(this);
            return;
        }

        int seg = HitChannelSegment(p);
        if (seg >= 0)
        {
            OutputChannelMode mode = ChannelValues[seg];
            if (_channel != mode)
            {
                _channel = mode;
                Invalidate();
                ChannelChanged?.Invoke(this);
            }
            return;
        }

        if (HitBody(p) && p.Y < 84f)
        {
            // 点击卡片主体（标题/图标区域）也可以切换启用状态，方便操作。
            SelectionToggled?.Invoke(this);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Parent is IWheelHost host) host.HandleWheel(e.Delta);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}
