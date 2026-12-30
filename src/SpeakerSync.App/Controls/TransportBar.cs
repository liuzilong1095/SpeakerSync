using System.Drawing.Drawing2D;
using SpeakerSync.Core.Localization;
using SpeakerSync.Core.Sync;
using PlaybackState = SpeakerSync.Core.Sync.PlaybackState;

namespace SpeakerSync.App.Controls;

/// <summary>底部播放控制条：播放/暂停、停止、进度、循环、主音量。</summary>
internal sealed class TransportBar : DpiControl
{
    private enum Part { None, Play, Stop, Seek, Loop, Volume }

    private bool _isPlaying;
    private bool _canPlay;
    private bool _hasPlayback;
    private bool _isLive;
    private bool _canSeek;
    private bool _loopEnabled;
    private bool _loopOn;
    private double _positionSeconds;
    private double? _totalSeconds;
    private int _volume = 70;

    private bool _draggingSeek;
    private double _dragSeekValue;
    private bool _draggingVolume;
    private Part _hoverPart = Part.None;
    private Part _pressedPart = Part.None;

    public TransportBar()
    {
        BackColor = Theme.Bg;
    }

    public event Action? PlayPauseClicked;
    public event Action? StopClicked;
    public event Action<double>? SeekRequested;
    public event Action? LoopToggled;
    public event Action<int>? VolumeChanged;
    public event Action<int>? VolumeCommitted;

    public void UpdatePlayback(PlaybackState state, double positionSeconds, double? totalSeconds, bool canSeek, bool isLive, bool canPlay)
    {
        bool isPlaying = state == PlaybackState.Playing;
        bool hasPlayback = state != PlaybackState.Stopped;
        if (_isPlaying == isPlaying && _hasPlayback == hasPlayback && _canPlay == canPlay &&
            _canSeek == canSeek && _isLive == isLive &&
            Math.Abs(_positionSeconds - positionSeconds) < 0.02 &&
            Nullable.Equals(_totalSeconds, totalSeconds))
            return;

        _isPlaying = isPlaying;
        _hasPlayback = hasPlayback;
        _canPlay = canPlay;
        _canSeek = canSeek;
        _isLive = isLive;
        _positionSeconds = Math.Max(0, positionSeconds);
        _totalSeconds = totalSeconds;
        Invalidate();
    }

    public void SetVolumeSilent(int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        if (_volume == volume) return;
        _volume = volume;
        Invalidate();
    }

    public void SetLoop(bool on, bool enabled)
    {
        if (_loopOn == on && _loopEnabled == enabled) return;
        _loopOn = on;
        _loopEnabled = enabled;
        Invalidate();
    }

    // ---- 逻辑布局 ----

    private RectangleF PlayRect(float w, float h) => new(24f, h / 2f - 24f, 48f, 48f);
    private RectangleF StopRect(float w, float h) => new(88f, h / 2f - 18f, 36f, 36f);
    private RectangleF LoopRect(float w, float h) => new(w - 366f, h / 2f - 17f, 80f, 34f);
    private RectangleF SeekTrackRect(float w, float h) => new(304f, h / 2f - 12f, Math.Max(80f, w - 304f - 386f), 24f);
    private RectangleF VolumeTrackRect(float w, float h) => new(w - 236f, h / 2f - 12f, 142f, 24f);

    private float SeekX0(float w) => SeekTrackRect(w, LogicalHeight).X + 8f;
    private float SeekX1(float w) => SeekTrackRect(w, LogicalHeight).Right - 8f;
    private float VolumeX0(float w) => VolumeTrackRect(w, LogicalHeight).X + 8f;
    private float VolumeX1(float w) => VolumeTrackRect(w, LogicalHeight).Right - 8f;

    private double DisplayFraction()
    {
        if (_draggingSeek) return _dragSeekValue;
        if (_totalSeconds is > 0) return Math.Clamp(_positionSeconds / _totalSeconds.Value, 0, 1);
        return 0;
    }

    private float SeekThumbX(float w)
    {
        double f = DisplayFraction();
        return SeekX0(w) + (float)(SeekX1(w) - SeekX0(w)) * (float)f;
    }

    private float VolumeThumbX(float w)
    {
        return VolumeX0(w) + (VolumeX1(w) - VolumeX0(w)) * (_volume / 100f);
    }

    private Part HitTest(PointF p, float w, float h)
    {
        if (PlayRect(w, h).Contains(p)) return Part.Play;
        if (StopRect(w, h).Contains(p)) return Part.Stop;
        if (LoopRect(w, h).Contains(p)) return Part.Loop;
        if (SeekTrackRect(w, h).Contains(p)) return Part.Seek;
        if (new RectangleF(VolumeTrackRect(w, h).X - 10f, VolumeTrackRect(w, h).Y, VolumeTrackRect(w, h).Width + 20f, VolumeTrackRect(w, h).Height).Contains(p))
            return Part.Volume;
        return Part.None;
    }

    // ---- 绘制 ----

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        Theme.FillRoundRect(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 20f, Color.FromArgb(17, 25, 36));
        Theme.DrawRoundRect(g, new RectangleF(0.75f, 0.75f, w - 1.5f, h - 1.5f), 19.5f, Theme.Border, 1.1f);

        float cy = h / 2f;

        // 播放/暂停
        RectangleF play = PlayRect(w, h);
        float pcx = play.X + play.Width / 2f, pcy = play.Y + play.Height / 2f;
        bool playHover = _hoverPart == Part.Play && _canPlay;
        Color playColor = _canPlay ? (_pressedPart == Part.Play && _hoverPart == Part.Play ? Theme.Blend(Theme.Accent, Color.Black, 0.15f) : playHover ? Theme.Blend(Theme.Accent, Color.White, 0.12f) : Theme.Accent) : Color.FromArgb(35, 50, 66);
        if (_canPlay && playHover) Theme.DrawCircle(g, pcx, pcy, 27f, Theme.Alpha(Theme.Accent, 28));
        Theme.DrawCircle(g, pcx, pcy, 24f, playColor);
        Color playInk = _canPlay ? Color.FromArgb(9, 20, 24) : Theme.TextFaint;
        if (_isPlaying)
        {
            Theme.FillRoundRect(g, new RectangleF(pcx - 6.4f, pcy - 7f, 4.6f, 14f), 2f, playInk);
            Theme.FillRoundRect(g, new RectangleF(pcx + 1.8f, pcy - 7f, 4.6f, 14f), 2f, playInk);
        }
        else
        {
            using var path = new GraphicsPath();
            path.AddPolygon(new[]
            {
                new PointF(pcx - 4.2f, pcy - 7.4f),
                new PointF(pcx + 7.6f, pcy),
                new PointF(pcx - 4.2f, pcy + 7.4f),
            });
            using var brush = new SolidBrush(playInk);
            g.FillPath(brush, path);
        }

        // 停止
        RectangleF stop = StopRect(w, h);
        float scx = stop.X + stop.Width / 2f, scy = stop.Y + stop.Height / 2f;
        bool stopEnabled = _hasPlayback;
        bool stopHover = _hoverPart == Part.Stop && stopEnabled;
        Color stopBg = !stopEnabled ? Color.FromArgb(20, 29, 41) : stopHover ? Color.FromArgb(32, 46, 64) : Color.FromArgb(24, 36, 51);
        Theme.DrawCircle(g, scx, scy, 17f, stopBg);
        Theme.DrawRing(g, scx, scy, 17f, !stopEnabled ? Theme.BorderSoft : stopHover ? Theme.BorderStrong : Theme.Border, 1.1f);
        Color stopFg = !stopEnabled ? Theme.TextFaint : stopHover ? Theme.Text : Theme.TextSecondary;
        Theme.FillRoundRect(g, new RectangleF(scx - 4.6f, scy - 4.6f, 9.2f, 9.2f), 2f, stopFg);

        // 时间
        double shownPos = _draggingSeek && _totalSeconds is > 0 ? _dragSeekValue * _totalSeconds.Value : _positionSeconds;
        string curText = FormatTime(shownPos);
        Font curFont = Theme.Font(16f, FontStyle.Bold);
        float curW = Theme.MeasureWidth(g, curText, curFont);
        Theme.DrawText(g, curText, curFont, new RectangleF(140f, 22f, 96f, 28f), _hasPlayback || _positionSeconds > 0.01 ? Theme.Text : Theme.TextSecondary);
        if (_totalSeconds is > 0)
        {
            string totalText = "/ " + FormatTime(_totalSeconds.Value);
            Theme.DrawText(g, totalText, Theme.Font(11.6f), new RectangleF(140f + curW + 6f, 26f, 80f, 24f), Theme.TextMuted);
            Theme.DrawText(g, Loc.ProgressLabel, Theme.Font(10.4f), new RectangleF(141f, 50f, 100f, 16f), Theme.TextFaint);
        }
        else
        {
            Theme.DrawText(g, _isLive ? Loc.LiveLabel : Loc.ContinuousLabel, Theme.Font(10.6f, FontStyle.Bold), new RectangleF(141f, 50f, 120f, 16f),
                _isLive ? Theme.Alpha(Theme.Danger, 220) : Theme.TextFaint);
        }

        // 进度条
        DrawSeekTrack(g, w, h, cy);

        // 循环按钮
        RectangleF loop = LoopRect(w, h);
        bool loopHover = _hoverPart == Part.Loop && _loopEnabled;
        Color loopBg = !_loopEnabled ? Color.FromArgb(18, 27, 39) : _loopOn ? Theme.Alpha(Theme.Accent, loopHover ? 44 : 32) : loopHover ? Color.FromArgb(30, 43, 60) : Color.FromArgb(23, 35, 50);
        Color loopBorder = !_loopEnabled ? Theme.BorderSoft : _loopOn ? Theme.Alpha(Theme.Accent, 120) : loopHover ? Theme.BorderStrong : Theme.Border;
        Color loopFg = !_loopEnabled ? Theme.TextFaint : _loopOn ? Theme.Accent : loopHover ? Theme.Text : Theme.TextSecondary;
        Theme.FillRoundRect(g, loop, 10f, loopBg);
        Theme.DrawRoundRect(g, new RectangleF(loop.X + 0.6f, loop.Y + 0.6f, loop.Width - 1.2f, loop.Height - 1.2f), 9.4f, loopBorder, 1.1f);
        DrawLoopGlyph(g, loop.X + 22f, loop.Y + loop.Height / 2f, loopFg);
        Theme.DrawText(g, Loc.LoopLabel, Theme.Font(11.8f), new RectangleF(loop.X + 36f, loop.Y, 42f, loop.Height), loopFg);

        // 音量
        DrawVolumeGlyph(g, w - 262f, cy, _volume == 0 ? Theme.TextFaint : Theme.TextSecondary);
        DrawVolumeTrack(g, w, h, cy);
        Theme.DrawText(g, _volume + "%", Theme.Font(12f, FontStyle.Bold), new RectangleF(w - 88f, cy - 10f, 60f, 20f), Theme.TextSecondary, StringAlignment.Far);
    }

    private void DrawSeekTrack(Graphics g, float w, float h, float cy)
    {
        float x0 = SeekX0(w), x1 = SeekX1(w);
        bool enabled = _canSeek && _totalSeconds is > 0;
        float trackH = 5f;
        Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, x1 - x0, trackH), trackH / 2f,
            enabled ? Color.FromArgb(38, 54, 74) : Color.FromArgb(27, 39, 54));
        if (!enabled) return;

        float thumbX = SeekThumbX(w);
        float fillW = Math.Max(0f, thumbX - x0);
        if (fillW > 0.5f)
        {
            using var brush = new LinearGradientBrush(new PointF(x0, cy), new PointF(x1, cy), Theme.Accent, Theme.AccentBlue);
            Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, Math.Max(fillW, trackH), trackH), trackH / 2f, brush);
        }

        bool hot = _draggingSeek || _hoverPart == Part.Seek;
        float r = _draggingSeek ? 8.2f : hot ? 8.0f : 7.2f;
        if (hot) Theme.DrawCircle(g, thumbX, cy, r + 4.5f, Theme.Alpha(Theme.Accent, _draggingSeek ? 46 : 30));
        Theme.DrawCircle(g, thumbX, cy, r, Color.FromArgb(244, 248, 253));
        if (hot) Theme.DrawCircle(g, thumbX, cy, 2.6f, Theme.Accent);
    }

    private void DrawVolumeTrack(Graphics g, float w, float h, float cy)
    {
        float x0 = VolumeX0(w), x1 = VolumeX1(w);
        float trackH = 4.6f;
        Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, x1 - x0, trackH), trackH / 2f, Color.FromArgb(38, 54, 74));
        float thumbX = VolumeThumbX(w);
        float fillW = Math.Max(0f, thumbX - x0);
        if (fillW > 0.5f)
            Theme.FillRoundRect(g, new RectangleF(x0, cy - trackH / 2f, Math.Max(fillW, trackH), trackH), trackH / 2f, Theme.Accent);

        bool hot = _draggingVolume || _hoverPart == Part.Volume;
        float r = _draggingVolume ? 7.6f : hot ? 7.4f : 6.6f;
        if (hot) Theme.DrawCircle(g, thumbX, cy, r + 4f, Theme.Alpha(Theme.Accent, _draggingVolume ? 46 : 28));
        Theme.DrawCircle(g, thumbX, cy, r, Color.FromArgb(244, 248, 253));
        if (hot) Theme.DrawCircle(g, thumbX, cy, 2.3f, Theme.Accent);
    }

    private static void DrawLoopGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using (var top = new GraphicsPath()) { top.AddArc(cx - 6.5f, cy - 5.2f, 13f, 10.4f, 200, 142); g.DrawPath(pen, top); }
        g.DrawLines(pen, new[]
        {
            new PointF(cx + 5.6f, cy - 4.6f), new PointF(cx + 6.2f, cy - 0.6f), new PointF(cx + 2.2f, cy - 1.4f),
        });
        using (var bottom = new GraphicsPath()) { bottom.AddArc(cx - 6.5f, cy - 5.2f, 13f, 10.4f, 20, 142); g.DrawPath(pen, bottom); }
        g.DrawLines(pen, new[]
        {
            new PointF(cx - 5.6f, cy + 4.6f), new PointF(cx - 6.2f, cy + 0.6f), new PointF(cx - 2.2f, cy + 1.4f),
        });
    }

    private static void DrawVolumeGlyph(Graphics g, float cx, float cy, Color color)
    {
        using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        Theme.FillRoundRect(g, new RectangleF(cx - 10f, cy - 3.5f, 5f, 7f), 1.4f, brush);
        using (var cone = new GraphicsPath())
        {
            cone.AddPolygon(new[]
            {
                new PointF(cx - 5.4f, cy - 2f), new PointF(cx - 1.2f, cy - 6f), new PointF(cx - 1.2f, cy + 6f), new PointF(cx - 5.4f, cy + 2f),
            });
            g.FillPath(brush, cone);
        }
        using (var arc = new GraphicsPath()) { arc.AddArc(cx - 2.5f, cy - 4.6f, 7f, 9.2f, -52, 104); g.DrawPath(pen, arc); }
        using (var arc = new GraphicsPath()) { arc.AddArc(cx - 2.5f, cy - 8.0f, 12f, 16f, -50, 100); g.DrawPath(pen, arc); }
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        int total = (int)Math.Floor(seconds);
        int h = total / 3600;
        int m = total % 3600 / 60;
        int s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    // ---- 交互 ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointF p = ToLogical(e.Location);
        float w = LogicalWidth, h = LogicalHeight;

        if (_draggingSeek)
        {
            _dragSeekValue = Math.Clamp((p.X - SeekX0(w)) / Math.Max(1f, SeekX1(w) - SeekX0(w)), 0f, 1f);
            Invalidate();
            return;
        }
        if (_draggingVolume)
        {
            SetVolumeFromX(p.X, w, notify: true);
            return;
        }

        Part hit = HitTest(p, w, h);
        bool clickable = hit switch
        {
            Part.Play => _canPlay,
            Part.Stop => _hasPlayback,
            Part.Loop => _loopEnabled,
            Part.Seek => _canSeek && _totalSeconds is > 0,
            Part.Volume => true,
            _ => false,
        };
        Part newHover = clickable ? hit : Part.None;
        if (newHover != _hoverPart)
        {
            _hoverPart = newHover;
            Cursor = newHover == Part.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_draggingSeek && !_draggingVolume && _hoverPart != Part.None)
        {
            _hoverPart = Part.None;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        PointF p = ToLogical(e.Location);
        float w = LogicalWidth, h = LogicalHeight;
        Part hit = HitTest(p, w, h);

        if (hit == Part.Seek && _canSeek && _totalSeconds is > 0)
        {
            _draggingSeek = true;
            Capture = true;
            _dragSeekValue = Math.Clamp((p.X - SeekX0(w)) / Math.Max(1f, SeekX1(w) - SeekX0(w)), 0f, 1f);
            Invalidate();
            return;
        }
        if (hit == Part.Volume)
        {
            _draggingVolume = true;
            Capture = true;
            SetVolumeFromX(p.X, w, notify: true);
            return;
        }
        if (hit == Part.Play && !_canPlay) return;
        if (hit == Part.Stop && !_hasPlayback) return;
        if (hit == Part.Loop && !_loopEnabled) return;

        _pressedPart = hit;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        PointF p = ToLogical(e.Location);
        float w = LogicalWidth, h = LogicalHeight;

        if (_draggingSeek)
        {
            _draggingSeek = false;
            Capture = false;
            double fraction = Math.Clamp((p.X - SeekX0(w)) / Math.Max(1f, SeekX1(w) - SeekX0(w)), 0f, 1f);
            Invalidate();
            SeekRequested?.Invoke(fraction);
            return;
        }
        if (_draggingVolume)
        {
            _draggingVolume = false;
            Capture = false;
            Invalidate();
            VolumeCommitted?.Invoke(_volume);
            return;
        }

        Part pressed = _pressedPart;
        _pressedPart = Part.None;
        if (pressed == Part.None) return;

        Part hit = HitTest(p, w, h);
        Invalidate();
        if (hit != pressed) return;
        switch (pressed)
        {
            case Part.Play: PlayPauseClicked?.Invoke(); break;
            case Part.Stop: StopClicked?.Invoke(); break;
            case Part.Loop: LoopToggled?.Invoke(); break;
        }
    }

    private void SetVolumeFromX(float x, float w, bool notify)
    {
        float t = Math.Clamp((x - VolumeX0(w)) / Math.Max(1f, VolumeX1(w) - VolumeX0(w)), 0f, 1f);
        int v = (int)Math.Round(t * 100f);
        if (v == _volume) return;
        _volume = v;
        Invalidate();
        if (notify) VolumeChanged?.Invoke(_volume);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Parent is IWheelHost host) host.HandleWheel(e.Delta);
    }
}
