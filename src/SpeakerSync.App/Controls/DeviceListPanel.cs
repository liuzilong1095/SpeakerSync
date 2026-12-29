using System.Drawing.Drawing2D;

namespace SpeakerSync.App.Controls;

internal interface IWheelHost
{
    void HandleWheel(int delta);
}

/// <summary>可滚动的扬声器卡片列表：自绘细滚动条，支持滚轮、拖动与点击跳转。</summary>
internal sealed class DeviceListPanel : DpiControl, IWheelHost
{
    private const float CardGap = 12f;
    private const float ScrollAreaWidth = 14f;

    private readonly List<DeviceCard> _cards = new();
    private float _scroll;
    private float _contentHeight;
    private float _maxScroll;

    private float _thumbX, _thumbY, _thumbH;
    private float _trackY, _trackH;
    private bool _draggingThumb;
    private float _dragGrabOffset;
    private bool _hoverScroll;

    public DeviceListPanel()
    {
        BackColor = Theme.Bg;
        AllowDrop = false;
    }

    public string EmptyTitle { get; set; } = "未检测到可用的扬声器";
    public string EmptySubtitle { get; set; } = "请连接扬声器，或检查 Windows 声音设置。";
    public bool WaitingForDevices { get; set; }

    public IReadOnlyList<DeviceCard> Cards => _cards;

    public void AddCard(DeviceCard card)
    {
        _cards.Add(card);
        Controls.Add(card);
        Relayout();
    }

    public void RemoveCard(DeviceCard card)
    {
        _cards.Remove(card);
        Controls.Remove(card);
        card.Dispose();
        Relayout();
    }

    public void ClearCards()
    {
        foreach (DeviceCard card in _cards.ToList())
        {
            Controls.Remove(card);
            card.Dispose();
        }
        _cards.Clear();
        _scroll = 0;
        Relayout();
    }

    public void Relayout()
    {
        float s = S;
        float w = LogicalWidth;
        float h = LogicalHeight;
        float cardW = Math.Max(200f, w - ScrollAreaWidth);

        float content = 0f;
        foreach (DeviceCard card in _cards) content += card.CardHeight + CardGap;
        if (_cards.Count > 0) content -= CardGap;
        _contentHeight = content;
        _maxScroll = Math.Max(0f, _contentHeight - h + 6f);
        _scroll = Math.Clamp(_scroll, 0f, _maxScroll);

        float y = 0f;
        foreach (DeviceCard card in _cards)
        {
            int cardH = (int)Math.Round(card.CardHeight * s);
            card.SetBounds(0, (int)Math.Round((y - _scroll) * s), (int)Math.Round(cardW * s), cardH);
            y += card.CardHeight + CardGap;
        }

        // 滚动条几何（逻辑坐标）
        float trackX = w - 6f;
        _trackY = 2f;
        _trackH = Math.Max(10f, h - 4f);
        if (_maxScroll > 0.5f && _contentHeight > 0)
        {
            _thumbH = Math.Max(40f, _trackH * Math.Min(1f, h / _contentHeight));
            _thumbX = trackX;
            _thumbY = _trackY + (_trackH - _thumbH) * (_scroll / _maxScroll);
        }
        else
        {
            _thumbH = 0;
        }
        Invalidate();
    }

    public void HandleWheel(int delta)
    {
        if (_maxScroll <= 0) return;
        _scroll = Math.Clamp(_scroll - delta / 120f * 76f, 0f, _maxScroll);
        Relayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        HandleWheel(e.Delta);
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        if (_cards.Count == 0)
        {
            float cx = w / 2f;
            float cy = Math.Max(120f, h / 2f - 54f);

            Theme.DrawCircle(g, cx, cy - 26f, 58f, Color.FromArgb(15, 24, 35));
            var tile = new RectangleF(cx - 32f, cy - 58f, 64f, 64f);
            Theme.DrawDeviceTile(g, tile, Core.Devices.DeviceKind.Speakers, dimmed: false);

            Theme.DrawText(g, EmptyTitle, Theme.Font(15.5f, FontStyle.Bold),
                new RectangleF(cx - 240f, cy + 20f, 480f, 26f), Theme.Text, StringAlignment.Center);
            Theme.DrawText(g, EmptySubtitle, Theme.Font(12f),
                new RectangleF(cx - 240f, cy + 48f, 480f, 22f), Theme.TextMuted, StringAlignment.Center);
            if (WaitingForDevices)
            {
                Theme.DrawText(g, "正在等待扬声器接入，插入后会自动开始同步。", Theme.Font(11.5f),
                    new RectangleF(cx - 240f, cy + 72f, 480f, 22f), Theme.Warning, StringAlignment.Center);
            }
        }

        if (_maxScroll > 0.5f && _thumbH > 0)
        {
            Theme.FillRoundRect(g, new RectangleF(_thumbX, _trackY, 5f, _trackH), 2.5f, Color.FromArgb(20, 31, 44));
            Color thumbColor = _draggingThumb ? Color.FromArgb(80, 112, 148) : _hoverScroll ? Color.FromArgb(62, 88, 118) : Color.FromArgb(42, 60, 82);
            Theme.FillRoundRect(g, new RectangleF(_thumbX, _thumbY, 5f, _thumbH), 2.5f, thumbColor);
        }

        // 卡片较少时，在下方显示热插拔说明，避免右侧显得空旷。
        if (_cards.Count > 0)
        {
            float hintY = _contentHeight - _scroll + 20f;
            if (hintY + 62f < h)
            {
                var rect = new RectangleF(0.5f, hintY, Math.Max(200f, w - ScrollAreaWidth - 2f), 58f);
                Theme.FillRoundRect(g, rect, 14f, Color.FromArgb(14, 22, 32));
                Theme.DrawDashedRoundRect(g, new RectangleF(rect.X + 0.8f, rect.Y + 0.8f, rect.Width - 1.6f, rect.Height - 1.6f), 13.2f,
                    Color.FromArgb(40, 58, 80), 1.1f, 4.5f, 4.5f);
                float cx = rect.X + 28f, cy = rect.Y + rect.Height / 2f;
                Theme.DrawCircle(g, cx, cy, 12.5f, Theme.Alpha(Theme.Accent, 26));
                using (var pen = new Pen(Theme.Accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, cx - 4.5f, cy, cx + 4.5f, cy);
                    g.DrawLine(pen, cx, cy - 4.5f, cx, cy + 4.5f);
                }
                Theme.DrawText(g, "热插拔已启用", Theme.Font(12.2f, FontStyle.Bold), new RectangleF(rect.X + 50f, rect.Y + 9f, rect.Width - 64f, 20f), Theme.TextSecondary);
                Theme.DrawText(g, "插入新扬声器会自动汇入当前播放位置；拔出时其余设备继续同步。", Theme.Font(11.1f),
                    new RectangleF(rect.X + 50f, rect.Y + 29f, rect.Width - 64f, 20f), Theme.TextMuted);
            }
        }
    }

    private bool InScrollZone(PointF p) => _maxScroll > 0.5f && p.X >= LogicalWidth - ScrollAreaWidth - 2f;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointF p = ToLogical(e.Location);
        if (_draggingThumb)
        {
            float usable = Math.Max(1f, _trackH - _thumbH);
            float thumbY = Math.Clamp(p.Y - _dragGrabOffset, _trackY, _trackY + usable);
            _scroll = (thumbY - _trackY) / usable * _maxScroll;
            Relayout();
            return;
        }

        bool hover = InScrollZone(p);
        if (hover != _hoverScroll)
        {
            _hoverScroll = hover;
            Cursor = hover ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverScroll)
        {
            _hoverScroll = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        PointF p = ToLogical(e.Location);
        if (!InScrollZone(p) || _thumbH <= 0) return;

        var thumb = new RectangleF(_thumbX - 4f, _thumbY, 13f, _thumbH);
        if (thumb.Contains(p))
        {
            _dragGrabOffset = p.Y - _thumbY;
        }
        else
        {
            // 点击轨道：把滑块中心跳到点击位置，并开始拖动
            _dragGrabOffset = _thumbH / 2f;
            float usable = Math.Max(1f, _trackH - _thumbH);
            _scroll = Math.Clamp((p.Y - _dragGrabOffset - _trackY) / usable, 0f, 1f) * _maxScroll;
            Relayout();
        }
        _draggingThumb = true;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_draggingThumb) return;
        _draggingThumb = false;
        Capture = false;
        Invalidate();
    }
}
