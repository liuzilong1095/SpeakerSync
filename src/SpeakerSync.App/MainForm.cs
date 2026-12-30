using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using SpeakerSync.App.Controls;
using SpeakerSync.Core.Audio;
using SpeakerSync.Core.Devices;
using SpeakerSync.Core.Localization;
using SpeakerSync.Core.Sources;
using SpeakerSync.Core.Sync;
using PlaybackState = SpeakerSync.Core.Sync.PlaybackState;

namespace SpeakerSync.App;

public sealed class MainForm : Form
{
    private const float LogicalDefaultW = 1240f;
    private const float LogicalDefaultH = 840f;
    private const float LogicalMinW = 1120f;
    private const float LogicalMinH = 820f;
    private const float ContentTop = 92f;
    private const float LeftX = 32f;
    private const float LeftW = 360f;
    private const float ColumnGap = 20f;
    private const float RightX = LeftX + LeftW + ColumnGap; // 412
    private const float SourcePanelH = 408f;
    private const float TransportH = 88f;
    private const float RightMargin = 32f;

    private readonly DeviceService _deviceService;
    private readonly SyncEngine _engine;
    private readonly AppSettings _settings;

    private readonly SourcePanel _sourcePanel;
    private readonly SyncInfoPanel _infoPanel;
    private readonly DeviceListPanel _deviceList;
    private readonly TransportBar _transport;
    private readonly ToggleSwitch _autoIncludeToggle;
    private readonly FlatButton _refreshButton;
    private readonly ToastControl _toast;
    private readonly System.Windows.Forms.Timer _uiTimer;

    private readonly Dictionary<string, DeviceInfo> _activeDevices = new();
    private readonly Dictionary<string, DeviceCard> _cards = new();
    private readonly Dictionary<string, float> _levels = new();
    private readonly Dictionary<string, OutputSnapshot> _snapshots = new();

    private AudioFileSource? _fileSource;
    private LoopbackSource? _loopbackSource;
    private TestToneSource? _testToneSource;
    private IAudioSource? _source;

    private SourceMode _mode = SourceMode.File;
    private string? _loopbackCaptureId;
    private string? _lastDefaultId;
    private bool _autoInclude;
    private int _volume;
    private bool _loopPref;

    private bool _layoutReady;
    private bool _firstDeviceApply = true;
    private bool _closing;
    private long _tick;

    private string _headerStatusText = Loc.StatusReady;
    private Color _headerStatusColor = Theme.TextSecondary;
    private bool _headerPulse;
    private string _countBadgeText = Loc.SelectedCount(0, 0);

    // 头部语言切换（中文 / EN）命中区域与悬停状态
    private RectangleF _langToggleRect;
    private int _hoverLang = -1;

    public MainForm()
    {
        _settings = AppSettings.Load();
        Loc.SetLanguage(LanguagePrefs.Resolve(_settings.Language));
        _autoInclude = _settings.AutoInclude;
        _volume = Math.Clamp(_settings.Volume, 0, 100);
        _loopPref = _settings.Loop;

        Text = Loc.AppTitle;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = true;
        KeyPreview = true;
        AllowDrop = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; } catch { Icon = SystemIcons.Application; }

        _deviceService = new DeviceService();
        _engine = new SyncEngine();

        _sourcePanel = new SourcePanel();
        _infoPanel = new SyncInfoPanel();
        _deviceList = new DeviceListPanel();
        _transport = new TransportBar();
        _autoIncludeToggle = new ToggleSwitch
        {
            Text = Loc.AutoInclude,
            BackColor = Color.Transparent,
            Width = 184,
            Height = 30,
        };
        _refreshButton = new FlatButton
        {
            Text = Loc.Refresh,
            ShowRefreshIcon = true,
            Kind = FlatButtonKind.Ghost,
            BackColor = Color.Transparent,
            Width = 78,
            Height = 30,
        };
        _toast = new ToastControl { BackColor = Color.Transparent };

        Controls.AddRange(new Control[]
        {
            _sourcePanel, _infoPanel, _deviceList, _transport, _autoIncludeToggle, _refreshButton, _toast,
        });

        _autoIncludeToggle.SetCheckedSilent(_autoInclude);
        _transport.SetVolumeSilent(_volume);
        _engine.MasterVolume = VolumeToGain(_volume);
        _engine.Loop = false;

        _uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _uiTimer.Tick += (_, _) => OnUiTick();

        WireEvents();
    }

    private float S => DpiHelper.Scale(this);

    private void WireEvents()
    {
        _sourcePanel.ModeChanged += OnSourceModeChanged;
        _sourcePanel.ChooseFileRequested += OpenFileDialogAndLoad;

        _deviceService.DevicesChanged += OnDevicesChangedFromService;

        _engine.StateChanged += () => PostToUi(OnEngineStateChanged);
        _engine.PlaybackCompleted += () => PostToUi(OnPlaybackCompleted);
        _engine.SourceError += message => PostToUi(() => ShowToast(message, ToastKind.Error, 4400));

        _autoIncludeToggle.CheckedChanged += OnAutoIncludeChanged;
        _refreshButton.Click += (_, _) => OnRefreshClicked();

        _transport.PlayPauseClicked += OnPlayPauseClicked;
        _transport.StopClicked += OnStopClicked;
        _transport.SeekRequested += OnSeekRequested;
        _transport.LoopToggled += OnLoopToggled;
        _transport.VolumeChanged += OnVolumeChanged;
        _transport.VolumeCommitted += _ => SaveSettings();
        Loc.LanguageChanged += OnLanguageChanged;
    }

    // ------------------------------------------------------------------ 窗口生命周期与布局

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TryEnableDarkTitleBar();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _layoutReady = true;
        ApplyInitialBounds();
        _deviceService.RefreshNow();
        _uiTimer.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // 窗口真正显示时 DPI 才最终确定，这里再校正一次尺寸与位置。
        ApplyInitialBounds();
    }

    private void ApplyInitialBounds()
    {
        float s = DpiHelper.Scale(this);
        int targetW = (int)Math.Round(LogicalDefaultW * s);
        int targetH = (int)Math.Round(LogicalDefaultH * s);
        if (ClientSize.Width != targetW || ClientSize.Height != targetH)
            ClientSize = new Size(targetW, targetH);
        int extraW = Width - ClientSize.Width;
        int extraH = Height - ClientSize.Height;
        MinimumSize = new Size((int)Math.Round(LogicalMinW * s) + extraW, (int)Math.Round(LogicalMinH * s) + extraH);
        LayoutChildren();
        CenterOnWorkingArea();
    }

    private void CenterOnWorkingArea()
    {
        Rectangle wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        int x = wa.X + Math.Max(0, (wa.Width - Width) / 2);
        int y = wa.Y + Math.Max(0, (wa.Height - Height) / 2);
        Location = new Point(x, y);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_layoutReady) LayoutChildren();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_layoutReady) LayoutChildren();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        Loc.LanguageChanged -= OnLanguageChanged;
        _uiTimer.Stop();
        SaveSettings();
        try { _engine.Dispose(); } catch { }
        try { _deviceService.Dispose(); } catch { }
        DisposeSources();
        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_closing)
        {
            switch (keyData)
            {
                case Keys.Space:
                    OnPlayPauseClicked();
                    return true;
                case Keys.Escape:
                    OnStopClicked();
                    return true;
                case Keys.Left:
                case Keys.Right:
                    if (_engine.CanSeek && _engine.TotalFrames is long total && total > 0)
                    {
                        long delta = PcmFormat.SampleRate * 5L * (keyData == Keys.Right ? 1 : -1);
                        _engine.Seek(Math.Clamp(_engine.PositionFrames + delta, 0, total));
                        RefreshUiFromEngine();
                    }
                    return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void LayoutChildren()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        float s = S;
        float w = ClientSize.Width / s;
        float h = ClientSize.Height / s;

        float transportY = h - TransportH - 20f;
        float contentBottom = transportY - 12f;

        SetLogicalBounds(_sourcePanel, LeftX, ContentTop, LeftW, SourcePanelH, s);
        float infoY = ContentTop + SourcePanelH + 16f;
        SetLogicalBounds(_infoPanel, LeftX, infoY, LeftW, Math.Max(80f, contentBottom - infoY), s);

        float rightW = Math.Max(300f, w - RightX - RightMargin);
        SetLogicalBounds(_deviceList, RightX, ContentTop + 44f, rightW, Math.Max(120f, contentBottom - (ContentTop + 44f)), s);
        _deviceList.Relayout();

        SetLogicalBounds(_transport, LeftX, transportY, Math.Max(600f, w - LeftX - RightMargin), TransportH, s);

        SetLogicalBounds(_refreshButton, w - RightMargin - 78f, ContentTop + 2f, 78f, 30f, s);
        SetLogicalBounds(_autoIncludeToggle, w - RightMargin - 78f - 10f - 184f, ContentTop + 2f, 184f, 30f, s);

        if (_toast.Visible) _toast.PositionIn(this);
        Invalidate();
    }

    private static void SetLogicalBounds(Control c, float x, float y, float w, float h, float s)
    {
        c.SetBounds((int)Math.Round(x * s), (int)Math.Round(y * s), (int)Math.Round(w * s), (int)Math.Round(h * s));
    }

    // ------------------------------------------------------------------ 绘制

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // 背景在 OnPaint 中统一绘制，避免闪烁。
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(S, S);

        float w = ClientSize.Width / S;

        // 柔和的背景光晕
        DrawGlow(g, new RectangleF(-300f, -360f, 1050f, 800f), Color.FromArgb(30, 62, 214, 180));
        DrawGlow(g, new RectangleF(w - 560f, -380f, 960f, 780f), Color.FromArgb(22, 96, 140, 255));

        // 品牌头部（按当前语言动态排版：中文为「声聚 + SpeakerSync + 标语」，英文为「SpeakerSync + 标语」）
        Theme.DrawLogo(g, new RectangleF(LeftX, 22f, 42f, 42f));
        Font brandFont = Theme.Font(25f, FontStyle.Bold);
        string brandTitle = Loc.BrandTitle;
        float brandW = Theme.MeasureWidth(g, brandTitle, brandFont);
        Theme.DrawText(g, brandTitle, brandFont, new RectangleF(LeftX + 54f, 18f, brandW + 16f, 46f), Theme.Text);
        float cursorX = LeftX + 54f + brandW + 12f;
        string brandBadge = Loc.BrandBadge;
        if (!string.IsNullOrEmpty(brandBadge))
        {
            Font brandBadgeFont = Theme.Font(12.4f, FontStyle.Bold);
            float brandBadgeW = Theme.MeasureWidth(g, brandBadge, brandBadgeFont);
            Theme.DrawText(g, brandBadge, brandBadgeFont, new RectangleF(cursorX, 32f, brandBadgeW + 12f, 24f), Theme.Alpha(Theme.Accent, 225));
            cursorX += brandBadgeW + 14f;
            using (var pen = new Pen(Theme.Border, 1.2f))
                g.DrawLine(pen, cursorX, 29f, cursorX, 58f);
            cursorX += 14f;
        }
        Font tagFont = Theme.Font(12.2f);
        Theme.DrawText(g, Loc.Tagline, tagFont, new RectangleF(cursorX, 30f, Theme.MeasureWidth(g, Loc.Tagline, tagFont) + 16f, 26f), Theme.TextMuted);

        // 右上状态胶囊
        Font statusFont = Theme.Font(12.2f, FontStyle.Bold);
        float statusW = Theme.MeasureWidth(g, _headerStatusText, statusFont);
        float pillW = statusW + 46f;
        var pill = new RectangleF(w - RightMargin - pillW, 25f, pillW, 34f);
        Theme.FillRoundRect(g, pill, 17f, Theme.Alpha(_headerStatusColor, 18));
        Theme.DrawRoundRect(g, new RectangleF(pill.X + 0.6f, pill.Y + 0.6f, pill.Width - 1.2f, pill.Height - 1.2f), 16.4f, Theme.Alpha(_headerStatusColor, 74), 1.1f);
        float dotX = pill.X + 19f, dotY = pill.Y + pill.Height / 2f;
        if (_headerPulse)
        {
            float phase = (_tick % 28) / 28f;
            Theme.DrawRing(g, dotX, dotY, 4.5f + phase * 6f, Theme.Alpha(_headerStatusColor, (int)(80 * (1f - phase))), 1.4f);
        }
        Theme.DrawCircle(g, dotX, dotY, 3.8f, _headerStatusColor);
        Theme.DrawText(g, _headerStatusText, statusFont, new RectangleF(pill.X + 30f, pill.Y, pillW - 36f, pill.Height), _headerStatusColor);

        // 语言切换（位于状态胶囊左侧）
        DrawLanguageToggle(g, pill);

        // 右列标题与计数徽标
        float headerY = ContentTop + 2f;
        Font colTitleFont = Theme.Font(17f, FontStyle.Bold);
        Theme.DrawText(g, Loc.OutputSpeakers, colTitleFont, new RectangleF(RightX, headerY, 260f, 30f), Theme.Text);
        float colTitleW = Theme.MeasureWidth(g, Loc.OutputSpeakers, colTitleFont);
        Font badgeFont = Theme.Font(10.8f, FontStyle.Bold);
        float badgeW = Theme.MeasureWidth(g, _countBadgeText, badgeFont) + 22f;
        var badge = new RectangleF(RightX + colTitleW + 12f, headerY + 5f, badgeW, 22f);
        Theme.FillRoundRect(g, badge, 11f, Color.FromArgb(23, 35, 50));
        Theme.DrawRoundRect(g, new RectangleF(badge.X + 0.5f, badge.Y + 0.5f, badge.Width - 1f, badge.Height - 1f), 10.5f, Theme.Border, 1f);
        Theme.DrawText(g, _countBadgeText, badgeFont, badge, Theme.TextSecondary, StringAlignment.Center);
    }

    private void DrawLanguageToggle(Graphics g, RectangleF pill)
    {
        var track = new RectangleF(pill.X - 12f - 96f, 27f, 96f, 30f);
        _langToggleRect = track;
        Theme.FillRoundRect(g, track, 15f, Color.FromArgb(17, 26, 38));
        Theme.DrawRoundRect(g, new RectangleF(track.X + 0.6f, track.Y + 0.6f, track.Width - 1.2f, track.Height - 1.2f),
            14.4f, _hoverLang >= 0 ? Theme.BorderStrong : Theme.Border, 1.1f);

        const float pad = 3f;
        float segW = (track.Width - pad * 2f) / 2f;
        for (int i = 0; i < 2; i++)
        {
            var seg = new RectangleF(track.X + pad + i * segW, track.Y + pad, segW, track.Height - pad * 2f);
            bool active = (int)Loc.Current == i;
            bool hover = _hoverLang == i && !active;
            if (active)
            {
                Theme.FillRoundRect(g, seg, 12f, Theme.Alpha(Theme.Accent, 34));
                Theme.DrawRoundRect(g, new RectangleF(seg.X + 0.5f, seg.Y + 0.5f, seg.Width - 1f, seg.Height - 1f),
                    11.5f, Theme.Alpha(Theme.Accent, 110), 1f);
            }
            else if (hover)
            {
                Theme.FillRoundRect(g, seg, 12f, Theme.SurfaceHover);
            }
            Color fg = active ? Theme.Accent : hover ? Theme.Text : Theme.TextMuted;
            Font font = Theme.Font(i == 0 ? 11.2f : 11f, active ? FontStyle.Bold : FontStyle.Regular);
            Theme.DrawText(g, i == 0 ? "中文" : "EN", font, new RectangleF(seg.X, seg.Y - 0.5f, seg.Width, seg.Height), fg, StringAlignment.Center);
        }
    }

    private int HitLanguageSegment(PointF p)
    {
        if (_langToggleRect.Width <= 0 || !_langToggleRect.Contains(p)) return -1;
        const float pad = 3f;
        float segW = (_langToggleRect.Width - pad * 2f) / 2f;
        int idx = (int)((p.X - _langToggleRect.X - pad) / segW);
        return Math.Clamp(idx, 0, 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        float s = S;
        PointF p = new(e.X / s, e.Y / s);
        int hit = HitLanguageSegment(p);
        if (hit != _hoverLang)
        {
            _hoverLang = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            InvalidateHeader();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverLang != -1)
        {
            _hoverLang = -1;
            Cursor = Cursors.Default;
            InvalidateHeader();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        float s = S;
        PointF p = new(e.X / s, e.Y / s);
        int hit = HitLanguageSegment(p);
        if (hit < 0) return;
        AppLanguage target = hit == 0 ? AppLanguage.Chinese : AppLanguage.English;
        if (target == Loc.Current) return;
        Loc.SetLanguage(target);
        _settings.Language = LanguagePrefs.ToSetting(target);
        SaveSettings();
    }

    private void OnLanguageChanged()
    {
        if (_closing || IsDisposed) return;
        Text = Loc.AppTitle;
        _autoIncludeToggle.Text = Loc.AutoInclude;
        _autoIncludeToggle.Invalidate();
        _refreshButton.Text = Loc.Refresh;
        _refreshButton.Invalidate();

        if (_fileSource != null) _sourcePanel.SetFileInfo(MakeFileInfo(_fileSource));
        foreach (DeviceCard card in _cards.Values)
        {
            if (card.Excluded)
                card.ExcludedReason = Loc.CardExcluded;
            card.Invalidate();
        }
        _sourcePanel.Invalidate();
        _infoPanel.Invalidate();
        _deviceList.Invalidate();
        _transport.Invalidate();
        _toast.HideToast();

        _hoverLang = -1;
        Cursor = Cursors.Default;
        RefreshUiFromEngine();
        Invalidate();
    }

    private static void DrawGlow(Graphics g, RectangleF rect, Color center)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(rect);
        using var brush = new PathGradientBrush(path)
        {
            CenterColor = center,
            SurroundColors = new[] { Color.FromArgb(0, center) },
            CenterPoint = new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f),
        };
        g.FillPath(brush, path);
    }

    private void InvalidateHeader()
    {
        if (IsDisposed) return;
        Invalidate(new Rectangle(0, 0, ClientSize.Width, (int)Math.Ceiling(82 * S)));
    }

    private void InvalidateRightHeader()
    {
        if (IsDisposed) return;
        int x = Math.Max(0, (int)Math.Floor((RightX - 8f) * S));
        int y = Math.Max(0, (int)Math.Floor((ContentTop - 4f) * S));
        Invalidate(new Rectangle(x, y, Math.Max(1, ClientSize.Width - x), (int)Math.Ceiling(46 * S)));
    }

    // ------------------------------------------------------------------ 设备发现与热插拔

    private void OnDevicesChangedFromService(IReadOnlyList<DeviceInfo> devices)
    {
        if (_closing || IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<IReadOnlyList<DeviceInfo>>(ApplyDevices), devices); }
            catch (InvalidOperationException) { }
            return;
        }
        ApplyDevices(devices);
    }

    private void ApplyDevices(IReadOnlyList<DeviceInfo> devices)
    {
        if (_closing) return;
        bool first = _firstDeviceApply;
        var newIds = devices.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var oldIds = _activeDevices.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = devices.Where(d => !oldIds.Contains(d.Id)).ToList();
        var removed = _activeDevices.Values.Where(d => !newIds.Contains(d.Id)).ToList();

        _activeDevices.Clear();
        foreach (DeviceInfo d in devices) _activeDevices[d.Id] = d;
        foreach (DeviceInfo d in devices)
        {
            if (_cards.TryGetValue(d.Id, out DeviceCard? card)) card.Device = d;
        }

        PlaybackState stateBefore = _engine.State;
        string? excludedId = CurrentExcludedId();

        // 1) 处理断开的设备
        foreach (DeviceInfo d in removed)
        {
            bool prefSelected = _settings.Devices.TryGetValue(d.Id, out DevicePref? p) && p.Selected;
            if (_cards.TryGetValue(d.Id, out DeviceCard? card))
            {
                _cards.Remove(d.Id);
                _deviceList.RemoveCard(card);
            }
            _levels.Remove(d.Id);
            _snapshots.Remove(d.Id);
            _engine.RemoveOutput(d.Id);

            if (!first)
            {
                if (prefSelected && stateBefore == PlaybackState.Playing)
                {
                    if (_engine.State == PlaybackState.Playing && _engine.IsWaitingForDevices)
                        ShowToast(Loc.ToastDisconnectedWaiting(ShortName(d.Name)), ToastKind.Warning, 3800);
                    else if (_engine.State == PlaybackState.Playing)
                        ShowToast(Loc.ToastDisconnectedOthers(ShortName(d.Name)), ToastKind.Info, 3200);
                    else
                        ShowToast(Loc.ToastDisconnected(ShortName(d.Name)), ToastKind.Info, 2800);
                }
                else
                {
                    ShowToast(Loc.ToastSpeakerDisconnected(ShortName(d.Name)), ToastKind.Info, 2600);
                }
            }
        }

        // 2) 处理新接入的设备（自动加入同步）
        foreach (DeviceInfo d in added)
        {
            DevicePref pref = GetPref(d);
            bool excluded = d.Id == excludedId;
            var card = new DeviceCard(d)
            {
                Selected = pref.Selected,
                Excluded = excluded,
                ExcludedReason = excluded ? Loc.CardExcluded : string.Empty,
                TrimMs = pref.TrimMs,
                GainDb = pref.GainDb,
                Channel = ParseChannel(pref.Channel),
                Expanded = pref.Expanded && !excluded,
            };
            WireCard(card);
            _cards[d.Id] = card;
            _levels[d.Id] = 0f;
            _deviceList.AddCard(card);

            if (excluded) _engine.RemoveOutput(d.Id);
            else if (pref.Selected) _engine.AddOutput(d, pref.TrimMs, pref.GainDb, card.Channel);
            else _engine.RemoveOutput(d.Id);

            if (!first)
            {
                if (excluded)
                    ShowToast(Loc.ToastConnectedExcluded(ShortName(d.Name)), ToastKind.Info, 3200);
                else if (pref.Selected)
                    ShowToast(Loc.ToastConnectedAuto(ShortName(d.Name)), ToastKind.Success, 3200);
                else
                    ShowToast(Loc.ToastConnectedIdle(ShortName(d.Name)), ToastKind.Info, 2800);
            }
        }

        // 3) 同步已有设备的排除状态
        foreach (DeviceInfo d in devices)
        {
            if (!_cards.TryGetValue(d.Id, out DeviceCard? card)) continue;
            bool excluded = d.Id == excludedId;
            if (card.Excluded == excluded) continue;
            DevicePref pref = GetPref(d);
            card.Excluded = excluded;
            card.ExcludedReason = excluded ? Loc.CardExcluded : string.Empty;
            card.Expanded = pref.Expanded && !excluded;
            if (excluded) _engine.RemoveOutput(d.Id);
            else if (pref.Selected) _engine.AddOutput(d, pref.TrimMs, pref.GainDb, ParseChannel(pref.Channel));
        }

        // 4) 默认输出设备变化：系统声音模式下切换回环捕获端
        string? newDefaultId = devices.FirstOrDefault(x => x.IsDefault)?.Id;
        string? oldDefaultId = _lastDefaultId;
        _lastDefaultId = newDefaultId;
        _firstDeviceApply = false;

        if (!first && _mode == SourceMode.System && !string.Equals(oldDefaultId, newDefaultId, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(_loopbackCaptureId, newDefaultId, StringComparison.OrdinalIgnoreCase))
        {
            SwitchLoopbackForDefaultChange(newDefaultId, devices);
        }

        _deviceList.WaitingForDevices = _engine.IsWaitingForDevices;
        _deviceList.Relayout();
        RefreshUiFromEngine();
    }

    private void WireCard(DeviceCard card)
    {
        card.SelectionToggled += OnCardSelectionToggled;
        card.ExpandToggled += OnCardExpandToggled;
        card.TrimCommitted += OnCardTrimCommitted;
        card.GainChanged += OnCardGainChanged;
        card.ChannelChanged += OnCardChannelChanged;
    }

    private static OutputChannelMode ParseChannel(string? value)
        => Enum.TryParse(value, ignoreCase: true, out OutputChannelMode mode) && Enum.IsDefined(mode)
            ? mode
            : OutputChannelMode.Stereo;

    private DevicePref GetPref(DeviceInfo device)
    {
        if (!_settings.Devices.TryGetValue(device.Id, out DevicePref? pref))
        {
            pref = new DevicePref { Selected = _autoInclude };
            _settings.Devices[device.Id] = pref;
        }
        return pref;
    }

    private string? CurrentExcludedId()
        => _mode == SourceMode.System && !string.IsNullOrEmpty(_loopbackCaptureId) ? _loopbackCaptureId : null;

    private bool AnySelectedOutputs()
    {
        string? excluded = CurrentExcludedId();
        return _activeDevices.Values.Any(d =>
            !string.Equals(d.Id, excluded, StringComparison.OrdinalIgnoreCase) &&
            _settings.Devices.TryGetValue(d.Id, out DevicePref? p) && p.Selected);
    }

    // ------------------------------------------------------------------ 卡片事件

    private void OnCardSelectionToggled(DeviceCard card)
    {
        if (_closing || card.Excluded) return;
        DeviceInfo d = card.Device;
        DevicePref pref = GetPref(d);
        pref.Selected = !pref.Selected;
        card.Selected = pref.Selected;

        if (pref.Selected)
        {
            _engine.AddOutput(d, pref.TrimMs, pref.GainDb, card.Channel);
        }
        else
        {
            _engine.RemoveOutput(d.Id);
            if (_engine.State == PlaybackState.Playing && _engine.IsWaitingForDevices)
                ShowToast(Loc.ToastAllDisabledWaiting, ToastKind.Info, 2800);
        }

        SaveSettings();
        RefreshUiFromEngine();
        InvalidateRightHeader();
    }

    private void OnCardExpandToggled(DeviceCard card)
    {
        DevicePref pref = GetPref(card.Device);
        pref.Expanded = card.Expanded;
        _deviceList.Relayout();
        SaveSettings();
    }

    private void OnCardTrimCommitted(DeviceCard card)
    {
        DeviceInfo d = card.Device;
        DevicePref pref = GetPref(d);
        pref.TrimMs = card.TrimMs;
        if (pref.Selected && !card.Excluded)
            _engine.UpdateOutput(d.Id, pref.TrimMs, pref.GainDb, ParseChannel(pref.Channel));
        SaveSettings();
        RefreshUiFromEngine();
    }

    private void OnCardGainChanged(DeviceCard card)
    {
        DeviceInfo d = card.Device;
        DevicePref pref = GetPref(d);
        pref.GainDb = card.GainDb;
        if (pref.Selected && !card.Excluded)
            _engine.UpdateOutput(d.Id, pref.TrimMs, pref.GainDb, ParseChannel(pref.Channel));
    }

    private void OnCardChannelChanged(DeviceCard card)
    {
        DeviceInfo d = card.Device;
        DevicePref pref = GetPref(d);
        pref.Channel = card.Channel.ToString();
        if (pref.Selected && !card.Excluded)
            _engine.UpdateOutput(d.Id, pref.TrimMs, pref.GainDb, card.Channel);
        SaveSettings();
        RefreshUiFromEngine();
    }

    // ------------------------------------------------------------------ 音源与模式切换

    private void OnSourceModeChanged(SourceMode mode)
    {
        if (_closing || mode == _mode) return;
        ChangeMode(mode, fileToLoad: null);
    }

    private void ChangeMode(SourceMode newMode, string? fileToLoad)
    {
        if (_engine.State != PlaybackState.Stopped) _engine.Stop();
        SourceMode oldMode = _mode;

        // 离开旧模式
        if (oldMode == SourceMode.System)
        {
            DisposeLoopbackSource();
            _loopbackCaptureId = null;
        }
        else if (oldMode == SourceMode.TestTone)
        {
            DisposeToneSource();
        }

        _mode = newMode;
        _sourcePanel.SetMode(newMode);

        IAudioSource? newSource = null;
        string? error = null;

        if (newMode == SourceMode.File)
        {
            if (!string.IsNullOrEmpty(fileToLoad))
            {
                try
                {
                    var fs = new AudioFileSource(fileToLoad);
                    AudioFileSource? old = _fileSource;
                    _fileSource = fs;
                    _sourcePanel.SetFileInfo(MakeFileInfo(fs));
                    old?.Dispose();
                }
                catch (Exception ex)
                {
                    error = Loc.ErrorLoadFile(ex.Message);
                }
            }
            newSource = _fileSource;
        }
        else if (newMode == SourceMode.System)
        {
            string? defaultId = _deviceService.GetDefaultRenderDeviceId();
            string? defaultName = _deviceService.GetDefaultRenderDeviceName();
            if (defaultId != null)
            {
                try
                {
                    _loopbackSource = new LoopbackSource(defaultId, defaultName ?? Loc.DefaultOutputDeviceName);
                    _loopbackSource.Failed += OnLoopbackFailed;
                    _loopbackCaptureId = defaultId;
                    newSource = _loopbackSource;
                }
                catch (Exception ex)
                {
                    error = Loc.ErrorCaptureSystem(ex.Message);
                    _loopbackCaptureId = null;
                }
            }
            else
            {
                error = Loc.ErrorNoDefaultPlayback;
            }
        }
        else
        {
            _testToneSource = new TestToneSource();
            newSource = _testToneSource;
        }

        _source = newSource;
        _engine.SetSource(newSource);
        UpdateLoopSetting();
        ApplyExclusionsAndSyncOutputs();
        UpdateSourcePanelModeInfo();
        UpdateLoopSetting();
        RefreshUiFromEngine();

        if (error != null) ShowToast(error, ToastKind.Error, 4400);
    }

    private void ApplyExclusionsAndSyncOutputs()
    {
        string? excludedId = CurrentExcludedId();
        foreach (DeviceInfo d in _activeDevices.Values.ToList())
        {
            if (!_cards.TryGetValue(d.Id, out DeviceCard? card)) continue;
            DevicePref pref = GetPref(d);
            bool excluded = string.Equals(d.Id, excludedId, StringComparison.OrdinalIgnoreCase);
            card.Excluded = excluded;
            card.ExcludedReason = excluded ? Loc.CardExcluded : string.Empty;
            card.Selected = pref.Selected;
            card.TrimMs = pref.TrimMs;
            card.GainDb = pref.GainDb;
            card.Channel = ParseChannel(pref.Channel);
            card.Expanded = pref.Expanded && !excluded;

            if (excluded) _engine.RemoveOutput(d.Id);
            else if (pref.Selected) _engine.AddOutput(d, pref.TrimMs, pref.GainDb, card.Channel);
            else _engine.RemoveOutput(d.Id);
        }
        _deviceList.Relayout();
    }

    private void UpdateLoopSetting()
    {
        bool enabled = _mode == SourceMode.File;
        _engine.Loop = enabled && _loopPref;
        _transport.SetLoop(_loopPref, enabled);
    }

    private void UpdateSourcePanelModeInfo()
    {
        if (_mode == SourceMode.System)
            _sourcePanel.SetCapture(_loopbackSource?.CaptureDeviceName, _loopbackSource != null);
    }

    private void OpenFileDialogAndLoad()
    {
        using var dialog = new OpenFileDialog
        {
            Title = Loc.FileDialogTitle,
            Filter = Loc.FileDialogFilter,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (!string.IsNullOrEmpty(_settings.LastDirectory) && Directory.Exists(_settings.LastDirectory))
            dialog.InitialDirectory = _settings.LastDirectory;

        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings.LastDirectory = Path.GetDirectoryName(dialog.FileName);
        LoadFile(dialog.FileName, autoPlay: true);
    }

    private void LoadFile(string path, bool autoPlay)
    {
        ChangeMode(SourceMode.File, fileToLoad: path);
        if (_source == null) return;

        if (autoPlay)
        {
            if (AnySelectedOutputs())
            {
                _engine.Play();
            }
            else
            {
                ShowToast(Loc.ToastFileLoadedNoSpeaker, ToastKind.Info, 3400);
            }
        }
        RefreshUiFromEngine();
    }

    private static FileDisplayInfo MakeFileInfo(AudioFileSource fs)
    {
        TimeSpan d = fs.Duration;
        string dur = d.TotalHours >= 1 ? $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00}" : $"{d.Minutes:00}:{d.Seconds:00}";
        return new FileDisplayInfo(fs.Name, fs.Detail, dur);
    }

    private void OnLoopbackFailed(string message)
    {
        PostToUi(() =>
        {
            if (_closing || _mode != SourceMode.System || _loopbackSource == null) return;
            _engine.Stop();
            ShowToast(message, ToastKind.Warning, 4400);
            RefreshUiFromEngine();
        });
    }

    private void SwitchLoopbackForDefaultChange(string? newDefaultId, IReadOnlyList<DeviceInfo> devices)
    {
        bool wasPlaying = _engine.State == PlaybackState.Playing;
        if (_engine.State != PlaybackState.Stopped) _engine.Stop();
        DisposeLoopbackSource();
        _loopbackCaptureId = null;

        if (newDefaultId == null)
        {
            _source = null;
            _engine.SetSource(null);
            ApplyExclusionsAndSyncOutputs();
            UpdateSourcePanelModeInfo();
            RefreshUiFromEngine();
            ShowToast(Loc.ToastDefaultDeviceRemoved, ToastKind.Warning, 4200);
            return;
        }

        try
        {
            string name = devices.FirstOrDefault(d => d.Id == newDefaultId)?.Name
                          ?? _deviceService.GetDefaultRenderDeviceName() ?? Loc.DefaultOutputDeviceName;
            _loopbackSource = new LoopbackSource(newDefaultId, name);
            _loopbackSource.Failed += OnLoopbackFailed;
            _loopbackCaptureId = newDefaultId;
            _source = _loopbackSource;
            _engine.SetSource(_loopbackSource);
            ApplyExclusionsAndSyncOutputs();
            UpdateSourcePanelModeInfo();
            UpdateLoopSetting();
            if (wasPlaying) _engine.Play();
            RefreshUiFromEngine();
            ShowToast(Loc.ToastLoopbackReconnected, ToastKind.Info, 3600);
        }
        catch (Exception ex)
        {
            _source = null;
            _engine.SetSource(null);
            ApplyExclusionsAndSyncOutputs();
            UpdateSourcePanelModeInfo();
            RefreshUiFromEngine();
            ShowToast(Loc.ToastLoopbackSwitchFailed(ex.Message), ToastKind.Error, 4200);
        }
    }

    private void DisposeLoopbackSource()
    {
        if (_loopbackSource == null) return;
        _loopbackSource.Failed -= OnLoopbackFailed;
        try { _loopbackSource.Dispose(); } catch { }
        _loopbackSource = null;
    }

    private void DisposeToneSource()
    {
        if (_testToneSource == null) return;
        try { _testToneSource.Dispose(); } catch { }
        _testToneSource = null;
    }

    private void DisposeSources()
    {
        DisposeLoopbackSource();
        DisposeToneSource();
        if (_fileSource != null)
        {
            try { _fileSource.Dispose(); } catch { }
            _fileSource = null;
        }
        _source = null;
    }

    // ------------------------------------------------------------------ 传输控制

    private void OnPlayPauseClicked()
    {
        if (_closing) return;
        PlaybackState state = _engine.State;
        if (state == PlaybackState.Playing)
        {
            _engine.Pause();
            RefreshUiFromEngine();
            return;
        }
        if (state == PlaybackState.Paused)
        {
            _engine.Resume();
            RefreshUiFromEngine();
            return;
        }

        if (_mode == SourceMode.File && _fileSource == null)
        {
            OpenFileDialogAndLoad();
            return;
        }

        if (_source == null)
        {
            if (_mode == SourceMode.System)
            {
                ChangeMode(SourceMode.System, null);
                if (_source == null) return;
            }
            else
            {
                return;
            }
        }

        bool anyOutput = AnySelectedOutputs();
        _engine.Play();
        if (!anyOutput)
            ShowToast(Loc.ToastNoSpeakerWaiting, ToastKind.Info, 3600);
        RefreshUiFromEngine();
    }

    private void OnStopClicked()
    {
        if (_engine.State == PlaybackState.Stopped) return;
        _engine.Stop();
        RefreshUiFromEngine();
    }

    private void OnSeekRequested(double fraction)
    {
        long? total = _engine.TotalFrames;
        if (!_engine.CanSeek || !total.HasValue || total.Value <= 0) return;
        long frame = (long)Math.Round(Math.Clamp(fraction, 0, 1) * total.Value);
        _engine.Seek(frame);
        RefreshUiFromEngine();
    }

    private void OnLoopToggled()
    {
        if (_mode != SourceMode.File) return;
        _loopPref = !_loopPref;
        UpdateLoopSetting();
        SaveSettings();
        RefreshUiFromEngine();
    }

    private void OnVolumeChanged(int volume)
    {
        _volume = Math.Clamp(volume, 0, 100);
        _engine.MasterVolume = VolumeToGain(_volume);
    }

    private void OnAutoIncludeChanged(bool value)
    {
        _autoInclude = value;
        SaveSettings();
    }

    private void OnRefreshClicked()
    {
        _deviceService.RefreshNow();
        ShowToast(Loc.ToastRefreshDone, ToastKind.Info, 1800);
    }

    private static float VolumeToGain(int volume)
        => (float)Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.6);

    private void OnEngineStateChanged()
    {
        if (_closing) return;
        RefreshUiFromEngine();
    }

    private void OnPlaybackCompleted()
    {
        if (_closing) return;
        RefreshUiFromEngine();
        ShowToast(Loc.ToastPlaybackCompleted, ToastKind.Success, 2600);
    }

    // ------------------------------------------------------------------ 界面刷新

    private void OnUiTick()
    {
        if (_closing) return;
        _tick++;
        RefreshUiFromEngine();
        if (_headerPulse) InvalidateHeader();
    }

    private void RefreshUiFromEngine()
    {
        if (_closing || IsDisposed) return;

        PlaybackState state = _engine.State;
        IReadOnlyList<OutputSnapshot> snapshots = _engine.GetOutputSnapshots();
        _snapshots.Clear();
        foreach (OutputSnapshot snapshot in snapshots) _snapshots[snapshot.DeviceId] = snapshot;

        bool playing = state == PlaybackState.Playing;

        foreach (DeviceCard card in _cards.Values)
        {
            DeviceInfo d = card.Device;
            _snapshots.TryGetValue(d.Id, out OutputSnapshot? snap);

            float target = 0f;
            bool meterActive = false;
            if (playing && snap != null && snap.Attached)
            {
                float peak = Math.Clamp(snap.Peak / 32767f, 0f, 1f);
                target = (float)Math.Sqrt(peak);
                meterActive = true;
            }

            _levels.TryGetValue(d.Id, out float current);
            float next = target > current
                ? current + (target - current) * 0.70f
                : current * 0.80f;
            if (next < 0.004f) next = 0f;
            _levels[d.Id] = next;

            (CardStatus status, string text, string? hint) = BuildCardStatus(card, snap, state);
            card.SetRuntime(status, text, next, meterActive, hint);
        }

        double posSec = _engine.PositionFrames / (double)PcmFormat.SampleRate;
        long? totalFrames = _engine.TotalFrames;
        double? totalSec = totalFrames is > 0 ? totalFrames.Value / (double)PcmFormat.SampleRate : null;
        _transport.UpdatePlayback(state, posSec, totalSec, _engine.CanSeek, _engine.IsLiveSource, canPlay: true);

        _sourcePanel.SetPlaying(playing);
        _sourcePanel.TickAnimation();

        bool waiting = _engine.IsWaitingForDevices;
        if (_deviceList.WaitingForDevices != waiting)
        {
            _deviceList.WaitingForDevices = waiting;
            _deviceList.Invalidate();
        }

        UpdateHeaderMetrics(state, waiting);
    }

    private (CardStatus Status, string Text, string? Hint) BuildCardStatus(DeviceCard card, OutputSnapshot? snap, PlaybackState state)
    {
        if (card.Excluded)
            return (CardStatus.Excluded, Loc.CardExcluded, null);

        DevicePref pref = GetPref(card.Device);
        if (!pref.Selected)
            return (CardStatus.Idle, Loc.CardDisabled, null);

        if (state == PlaybackState.Stopped)
            return (CardStatus.Idle, Loc.CardSelectedReady, null);

        if (state == PlaybackState.Paused)
            return (CardStatus.Paused, Loc.CardPaused, null);

        if (snap != null && snap.Attached)
        {
            string text = Loc.CardSyncStatus(snap.BufferedMs, FormatPpm(snap.CorrectionPpm));
            if (snap.UnderrunFrames > 0) text += Loc.CardUnderrun(snap.UnderrunFrames);
            return (CardStatus.Playing, text, null);
        }

        if (snap != null && snap.Health == OutputHealth.Error && !string.IsNullOrEmpty(snap.Error))
            return (CardStatus.Error, Loc.CardConnectFailed(snap.Error), Loc.CardOpenFailedHint(snap.Error));

        return (CardStatus.Connecting, Loc.CardConnecting, null);
    }

    private static string FormatPpm(double ppm)
    {
        int p = (int)Math.Round(ppm, MidpointRounding.AwayFromZero);
        if (p == 0) return "±0 ppm";
        return (p > 0 ? "+" : string.Empty) + p + " ppm";
    }

    private void UpdateHeaderMetrics(PlaybackState state, bool waiting)
    {
        string? excluded = CurrentExcludedId();
        int selected = _activeDevices.Values.Count(d =>
            !string.Equals(d.Id, excluded, StringComparison.OrdinalIgnoreCase) &&
            _settings.Devices.TryGetValue(d.Id, out DevicePref? p) && p.Selected);
        int total = _activeDevices.Count;
        string badge = Loc.SelectedCount(selected, total);

        string headerText;
        Color headerColor;
        bool pulse;
        string summary;
        Color summaryColor;

        switch (state)
        {
            case PlaybackState.Paused:
                headerText = Loc.StatusPaused;
                headerColor = Theme.AccentBlue;
                pulse = false;
                summary = Loc.SummaryPaused(selected);
                summaryColor = Theme.AccentBlue;
                break;
            case PlaybackState.Playing when waiting:
                headerText = Loc.StatusWaiting;
                headerColor = Theme.Warning;
                pulse = true;
                summary = Loc.SummaryWaiting;
                summaryColor = Theme.Warning;
                break;
            case PlaybackState.Playing:
                int sinks = _engine.ActiveSinkCount;
                headerText = Loc.StatusPlaying(sinks);
                headerColor = Theme.Accent;
                pulse = true;
                summary = Loc.SummaryPlaying(sinks);
                summaryColor = Theme.Accent;
                break;
            default:
                headerText = Loc.StatusReady;
                headerColor = Theme.TextSecondary;
                pulse = false;
                summary = _source == null ? Loc.SummaryIdleNoSource : Loc.SummaryIdle;
                summaryColor = Theme.TextMuted;
                break;
        }

        bool headerChanged = headerText != _headerStatusText || headerColor != _headerStatusColor;
        bool pulseChanged = pulse != _headerPulse;
        bool badgeChanged = badge != _countBadgeText;

        _headerStatusText = headerText;
        _headerStatusColor = headerColor;
        _headerPulse = pulse;
        _countBadgeText = badge;
        _infoPanel.SetSummary(summary, summaryColor);

        if (headerChanged || pulseChanged) InvalidateHeader();
        if (badgeChanged) InvalidateRightHeader();
    }

    // ------------------------------------------------------------------ 拖放

    private static bool IsSupportedAudioFile(string path)
        => AudioFileSource.SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        if (drgevent.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            drgevent.Effect = DragDropEffects.Copy;
            _sourcePanel.DragHover = _mode == SourceMode.File;
        }
        else
        {
            drgevent.Effect = DragDropEffects.None;
        }
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        _sourcePanel.DragHover = false;
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        _sourcePanel.DragHover = false;
        if (drgevent.Data?.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        string? audio = files.FirstOrDefault(IsSupportedAudioFile);
        if (audio == null)
        {
            ShowToast(Loc.ToastUnsupportedDrop, ToastKind.Warning, 3800);
            return;
        }
        _settings.LastDirectory = Path.GetDirectoryName(audio);
        LoadFile(audio, autoPlay: true);
    }

    // ------------------------------------------------------------------ 其他

    private void ShowToast(string message, ToastKind kind, int durationMs = 3200)
    {
        if (_closing || IsDisposed) return;
        _toast.ShowMessage(message, kind, this, durationMs);
    }

    private void PostToUi(Action action)
    {
        if (_closing || IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
            return;
        }
        action();
    }

    private static string ShortName(string name)
        => name.Length <= 20 ? name : name[..19] + "…";

    private void SaveSettings()
    {
        _settings.AutoInclude = _autoInclude;
        _settings.Volume = _volume;
        _settings.Loop = _loopPref;
        _settings.Save();
    }

    private void TryEnableDarkTitleBar()
    {
        try
        {
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            int corner = 2;
            DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
            int caption = ToColorRef(Theme.Bg);
            DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            int text = ToColorRef(Theme.Text);
            DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
            int border = ToColorRef(Theme.Border);
            DwmSetWindowAttribute(Handle, 34, ref border, sizeof(int));
        }
        catch
        {
            // 旧版 Windows 不支持这些属性时忽略，使用系统默认标题栏。
        }
    }

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
