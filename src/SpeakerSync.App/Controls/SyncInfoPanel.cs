using System.Drawing.Drawing2D;
using SpeakerSync.Core.Localization;

namespace SpeakerSync.App.Controls;

/// <summary>左侧“同步引擎”说明卡片：展示固定技术参数与当前引擎状态。</summary>
internal sealed class SyncInfoPanel : DpiControl
{
    private static (string Label, string Value)[] BuildRows() => new[]
    {
        (Loc.RowClockLabel, Loc.RowClockValue),
        (Loc.RowBufferLabel, Loc.RowBufferValue),
        (Loc.RowDriftLabel, Loc.RowDriftValue),
        (Loc.RowLatencyLabel, Loc.RowLatencyValue),
    };

    private string _summary = Loc.SummaryIdle;
    private Color _summaryColor = Theme.TextMuted;

    public SyncInfoPanel()
    {
        BackColor = Theme.Bg;
    }

    public void SetSummary(string summary, Color color)
    {
        if (_summary == summary && _summaryColor == color) return;
        _summary = summary;
        _summaryColor = color;
        Invalidate();
    }

    protected override void OnPaintLogical(Graphics g, float w, float h)
    {
        Theme.FillRoundRect(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 18f, Theme.Surface);
        Theme.DrawRoundRect(g, new RectangleF(0.75f, 0.75f, w - 1.5f, h - 1.5f), 17.5f, Theme.Border, 1.1f);

        Theme.DrawText(g, Loc.SyncTitle, Theme.Font(15.5f, FontStyle.Bold), new RectangleF(20f, 15f, 200f, 24f), Theme.Text);
        Theme.DrawText(g, "SYNC", Theme.Font(10f, FontStyle.Bold), new RectangleF(w - 90f, 18f, 70f, 20f), Theme.TextFaint, StringAlignment.Far);

        float y = 46f;
        foreach (var row in BuildRows())
        {
            Theme.DrawText(g, row.Label, Theme.Font(11.2f), new RectangleF(20f, y, 86f, 20f), Theme.TextMuted);
            Theme.DrawText(g, row.Value, Theme.Font(11.2f), new RectangleF(108f, y, w - 108f - 20f, 20f), Theme.TextSecondary, StringAlignment.Far);
            y += 21f;
        }

        using (var pen = new Pen(Theme.BorderSoft, 1f))
            g.DrawLine(pen, 20f, y + 4f, w - 20f, y + 4f);

        float sy = y + 13f;
        Theme.DrawCircle(g, 24f, sy + 9f, 3.2f, _summaryColor);
        Theme.DrawText(g, _summary, Theme.Font(11.6f, FontStyle.Bold), new RectangleF(34f, sy, w - 34f - 18f, 20f), _summaryColor);

        if (h >= 188f)
        {
            Theme.DrawText(g, Loc.SyncFooter, Theme.Font(10.4f),
                new RectangleF(20f, sy + 24f, w - 40f, 18f), Theme.TextFaint);
        }
    }
}
