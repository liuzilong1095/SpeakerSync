using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace SpeakerSync.App.Controls;

/// <summary>
/// 所有自绘控件的基类：绘制时统一缩放到 96 DPI 逻辑坐标，鼠标坐标再换算回逻辑坐标，
/// 从而在 125% / 150% / 200% 缩放下保持清晰、比例一致的界面。
/// </summary>
internal abstract class DpiControl : Control
{
    protected DpiControl()
    {
        SetStyle(ControlStyles.UserPaint |
                 ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        DoubleBuffered = true;
        TabStop = false;
    }

    /// <summary>物理像素 / 逻辑像素。</summary>
    protected float S => DpiHelper.Scale(this);

    protected float LogicalWidth => Width / S;

    protected float LogicalHeight => Height / S;

    protected PointF ToLogical(Point p) => new(p.X / S, p.Y / S);

    protected sealed override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (BackColor.A > 0) g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(S, S);
        OnPaintLogical(g, LogicalWidth, LogicalHeight);
    }

    protected abstract void OnPaintLogical(Graphics g, float w, float h);
}
