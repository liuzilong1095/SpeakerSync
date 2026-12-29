using System.Drawing.Drawing2D;

namespace SpeakerSync.App.Controls;

/// <summary>自绘滑块：逻辑高度 24，支持拖动、点击轨道、方向键与滚轮，按 Step 吸附。</summary>
internal sealed class ModernSlider : DpiControl
{
    private int _minimum;
    private int _maximum = 100;
    private int _step = 1;
    private int _value;
    private bool _dragging;
    private bool _hover;

    public ModernSlider()
    {
        BackColor = Theme.Surface;
        Height = 24;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
    }

    public int Minimum
    {
        get => _minimum;
        set { _minimum = value; _value = ClampSnap(_value); Invalidate(); }
    }

    public int Maximum
    {
        get => _maximum;
        set { _maximum = Math.Max(value, _minimum); _value = ClampSnap(_value); Invalidate(); }
    }

    public int Step
    {
        get => _step;
        set { _step = Math.Max(1, value); _value = ClampSnap(_value); Invalidate(); }
    }

    public int Value
    {
        get => _value;
        set
        {
            int next = ClampSnap(value);
            if (next == _value) return;
            _value = next;
            Invalidate();
            ValueChanged?.Invoke(_value);
        }
    }

    public Color AccentColor { get; set; } = Theme.Accent;
    public Color TrackColor { get; set; } = Color.FromArgb(38, 54, 74);
    public Color ThumbColor { get; set; } = Color.FromArgb(244, 248, 253);

    public event Action<int>? ValueChanged;
    public event Action<int>? ValueCommitted;

    public void SetValueSilent(int value)
    {
        int next = ClampSnap(value);
        if (next == _value) return;
        _value = next;
        Invalidate();
    }

    private int ClampSnap(int value)
    {
        if (_maximum <= _minimum) return _minimum;
        value = Math.Clamp(value, _minimum, _maximum);
        int offset = value - _minimum;
        int snapped = _minimum + (int)Math.Round(offset / (double)_step, MidpointRounding.AwayFromZero) * _step;
        return Math.Clamp(snapped, _minimum, _maximum);
    }

    private float ValueToX(float value, float w)
    {
        float x0 = 9f, x1 = w - 9f;
        float t = _maximum > _minimum ? (value - _minimum) / (float)(_maximum - _minimum) : 0f;
        return x0 + (x1 - x0) * Math.Clamp(t, 0f, 1f);
    }

    private int XToValue(float x, float w)
    {
        float x0 = 9f, x1 = w - 9f;
        float t = Math.Clamp((x - x0) / Math.Max(1f, x1 - x0), 0f, 1f);
        return ClampSnap(_minimum + (int)Math.Round(t * (_maximum - _minimum)));
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        float cy = h / 2f;
        float x0 = 9f, x1 = w - 9f;
        float trackH = 5f;
        bool enabled = Enabled;
        Color accent = enabled ? AccentColor : Theme.Blend(AccentColor, Theme.Border, 0.65f);
        Color track = enabled ? TrackColor : Color.FromArgb(28, 40, 55);

        Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, x1 - x0, trackH), trackH / 2f, track);

        float thumbX = ValueToX(_value, w);
        float fillW = Math.Max(0f, thumbX - x0);
        if (fillW > 0.5f)
        {
            Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, Math.Max(fillW, trackH), trackH), trackH / 2f, accent);
        }

        float r = _dragging ? 8.2f : _hover ? 8.0f : 7.2f;
        if (enabled && (_hover || _dragging || Focused))
        {
            Theme.DrawCircle(g, thumbX, cy, r + 4.2f, Theme.Alpha(accent, _dragging ? 46 : 30));
        }
        Theme.DrawCircle(g, thumbX, cy, r, enabled ? ThumbColor : Color.FromArgb(120, 134, 152));
        if (enabled && (_hover || _dragging))
            Theme.DrawCircle(g, thumbX, cy, 2.6f, accent);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled) return;
        Focus();
        _dragging = true;
        Capture = true;
        PointF p = ToLogical(e.Location);
        Value = XToValue(p.X, LogicalWidth);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        PointF p = ToLogical(e.Location);
        Value = XToValue(p.X, LogicalWidth);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_dragging) return;
        _dragging = false;
        Capture = false;
        Invalidate();
        ValueCommitted?.Invoke(_value);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Enabled) return;
        int delta = Math.Sign(e.Delta) * Math.Max(_step, _step * 2);
        int next = ClampSnap(_value + delta);
        if (next != _value)
        {
            Value = next;
            ValueCommitted?.Invoke(_value);
        }
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        int next = _value;
        switch (e.KeyCode)
        {
            case Keys.Left: next -= _step; break;
            case Keys.Right: next += _step; break;
            case Keys.Home: next = _minimum; break;
            case Keys.End: next = _maximum; break;
            case Keys.PageDown: next -= _step * 10; break;
            case Keys.PageUp: next += _step * 10; break;
            default: return;
        }
        e.Handled = true;
        next = ClampSnap(next);
        if (next == _value) return;
        Value = next;
        ValueCommitted?.Invoke(_value);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
}
